using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Omini.Shared.Data;
using Omini.Shared.Domain;
using Omini.Shared.Files;
using Omini.Shared.Web;

namespace Omini.Conversations;

/// <summary>Quản lý Fanpage: đăng bài (ảnh / album / video / liên kết / chữ), hẹn giờ, bình luận đầu tiên, tự trả lời theo từ khóa, tổng quan.</summary>
public partial class OmniCore
{
    public static readonly string[] FbPublishScopes = ["pages_manage_posts", "pages_read_engagement", "pages_manage_engagement", "pages_read_user_content", "read_insights", "pages_messaging"];

    public static List<int> MediaIds(string? json)
    {
        if (string.IsNullOrEmpty(json)) return [];
        try { return (JsonNode.Parse(json) as JsonArray ?? []).Select(x => int.TryParse(x?.ToString(), out var i) ? i : 0).Where(i => i > 0).ToList(); }
        catch { return []; }
    }

    /// <summary>Đăng một bài lên Trang ngay bây giờ. Lỗi Facebook → trạng thái failed + lý do (không ném lỗi).</summary>
    public async Task PublishPagePost(FbPagePost p)
    {
        p.Status = "publishing"; p.Attempts++; p.UpdatedAt = Clock.Now; p.Error = null;
        await db.SaveChangesAsync();
        try
        {
            await UsePage(p.PageId);                      // đăng bằng mã của đúng Page của bài
            p.PageId ??= await PageId();
            var pid = (await PageId()).NullIfEmpty() ?? "me";
            var msg = p.Message ?? "";
            if (p.CampaignId is int cid0 && await db.FbPageCampaigns.AsNoTracking().Where(x => x.Id == cid0).Select(x => x.Hashtag).FirstOrDefaultAsync() is { Length: > 0 } tag
                && !msg.Contains(tag, StringComparison.OrdinalIgnoreCase))
                msg = (msg.TrimEnd() + "\n\n" + tag).Trim();
            var ids = MediaIds(p.Media);
            var ups = await db.Uploads.AsNoTracking().Where(u => ids.Contains(u.Id)).ToListAsync();
            ups = ids.Select(i => ups.FirstOrDefault(u => u.Id == i)).Where(u => u is not null).ToList()!;
            string? postId = null, videoId = null;
            string Url(Upload u) { try { return FileStore.Url(u); } catch (FileError e) { throw new ChannelError(e.Message); } }

            if (p.Kind == "video")
            {
                var v = ups.FirstOrDefault(u => u.Kind == "video") ?? throw new ChannelError("Chưa chọn video");
                var res = await Graph(HttpMethod.Post, $"{pid}/videos", json: new Dictionary<string, object?> { ["file_url"] = Url(v), ["description"] = msg });
                videoId = res.Str("id");
                // Facebook xử lý video vài phút; id bài viết sẽ về qua webhook / đồng bộ (nối theo id video)
                try { postId = (await Graph(HttpMethod.Get, videoId!, new() { ["fields"] = "post_id" })).Str("post_id"); } catch (ChannelError) { }
            }
            else if (p.Kind == "photo" && ups.Count > 0)
            {
                var media = new JsonArray();
                foreach (var u in ups.Where(u => u.Kind == "image").Take(10))
                {
                    var ph = await Graph(HttpMethod.Post, $"{pid}/photos", json: new Dictionary<string, object?> { ["url"] = Url(u), ["published"] = false });
                    media.Add(new JsonObject { ["media_fbid"] = ph.Str("id") });
                }
                if (media.Count == 0) throw new ChannelError("Chưa chọn ảnh");
                var body = new Dictionary<string, object?> { ["attached_media"] = media };
                if (!string.IsNullOrWhiteSpace(msg)) body["message"] = msg;
                postId = (await Graph(HttpMethod.Post, $"{pid}/feed", json: body)).Str("id");
            }
            else
            {
                var body = new Dictionary<string, object?> { ["message"] = msg };
                if (p.Kind == "link" && !string.IsNullOrWhiteSpace(p.Link)) body["link"] = p.Link;
                if (string.IsNullOrWhiteSpace(msg) && body.Count == 1) throw new ChannelError("Bài viết chưa có nội dung");
                postId = (await Graph(HttpMethod.Post, $"{pid}/feed", json: body)).Str("id");
            }

            p.FbPostId = postId; p.FbVideoId = videoId; p.Status = "published"; p.PublishedAt = Clock.Now; p.UpdatedAt = Clock.Now;
            await db.SaveChangesAsync();
            if (postId is not null)
            {
                var post = await EnsurePost(postId);
                post.OwnerId ??= p.AssigneeId;
                await db.SaveChangesAsync();
                if (!string.IsNullOrWhiteSpace(p.FirstComment))
                {
                    try
                    {
                        var c = await Graph(HttpMethod.Post, $"{postId}/comments", json: new { message = p.FirstComment });
                        if (c.Str("id") is { } cid) await UpsertComment(post, cid, null, pid, "Trang", p.FirstComment, JsonValue.Create(DateTime.UtcNow.ToString("o")));
                    }
                    catch (ChannelError e) { log.LogWarning("first comment {Post}: {Err}", postId, e.Message); }
                }
            }
            log.LogInformation("fanpage.publish post={Id} fb={Fb} kind={Kind}", p.Id, postId ?? videoId, p.Kind);
        }
        catch (ChannelError e)
        {
            p.Status = "failed"; p.Error = e.Message.Trunc(1000); p.UpdatedAt = Clock.Now;
            log.LogWarning("fanpage.publish post={Id} failed: {Err}", p.Id, e.Message);
        }
        await db.SaveChangesAsync();
        poke.Send("fb");
    }

    /// <summary>Đăng các bài đã đến giờ hẹn (worker chạy mỗi 20 giây).</summary>
    public async Task<int> RunScheduledPosts()
    {
        var now = Clock.Now;
        // bài kẹt ở "đang đăng" quá 10 phút (máy chủ khởi động lại giữa chừng) → báo lỗi để người dùng thử lại
        await db.FbPagePosts.Where(x => x.Status == "publishing" && x.UpdatedAt < now - TimeSpan.FromMinutes(10))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "failed").SetProperty(x => x.Error, "Bị gián đoạn khi đang đăng — bấm Thử lại"));
        var due = await db.FbPagePosts.Where(x => x.Status == "scheduled" && x.ScheduledAt <= now).OrderBy(x => x.ScheduledAt).Take(5).ToListAsync();
        foreach (var p in due) await PublishPagePost(p);
        return due.Count;
    }

    // ------------------------------------------------------------------ tự trả lời bình luận theo từ khóa
    public record AutoRule(string Keywords, string Reply);

    public static List<AutoRule> AutoRules(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<AutoRule>>(json, J.Opts) ?? []; } catch { return []; }
    }

    /// <summary>Bình luận mới (≤ 15 phút) của khách khớp từ khóa → Trang trả lời bằng nội dung mẫu.</summary>
    async Task AutoReply(FbComment c)
    {
        if (c.IsPage || c.Status != "new" || Clock.Now - c.CreatedTime > TimeSpan.FromMinutes(15) || string.IsNullOrWhiteSpace(c.Message)) return;
        var cfg = await Settings();
        if (cfg.Get("fbp_autoreply_on") != "1") return;
        var text = c.Message.ToLowerInvariant();
        var rule = AutoRules(cfg.Get("fbp_autoreply_rules")).FirstOrDefault(r =>
            r.Keywords.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Any(k => k.Length > 0 && text.Contains(k.ToLowerInvariant())));
        if (rule is null || string.IsNullOrWhiteSpace(rule.Reply)) return;
        try
        {
            var name = (c.FromName ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
            var msg = rule.Reply.Replace("{ten}", name).Replace("{tên}", name);
            var res = await Graph(HttpMethod.Post, $"{c.FbId}/comments", json: new { message = msg });
            var now = Clock.Now;
            db.FbComments.Add(new FbComment
            {
                FbId = res.Str("id") ?? $"local-{now.Ticks}", PostId = c.PostId, ParentFbId = c.ParentFbId ?? c.FbId, FromId = await PageId(), FromName = "Trang",
                Message = msg, CreatedTime = now, IsPage = true, Status = "replied", CreatedAt = now,
            });
            c.Status = "replied"; c.RepliedAt = now;
            await db.SaveChangesAsync();
            log.LogInformation("fanpage.autoreply comment={Id} rule={Kw}", c.FbId, rule.Keywords);
        }
        catch (ChannelError e) { log.LogWarning("autoreply {Id}: {Err}", c.FbId, e.Message); }
    }

    // ------------------------------------------------------------------ tổng quan Fanpage
    static readonly ConcurrentDictionary<string, (DateTime At, JsonObject Data)> OverviewCache = new();

    public async Task<JsonObject> FanpageOverview(int days, bool fresh = false, string? pageId = null)
    {
        days = Math.Clamp(days, 1, 90);
        await UsePage(pageId);
        var pid = (await PageId()).NullIfEmpty() ?? "me";
        var ckey = $"{pid}:{days}";
        if (!fresh && OverviewCache.TryGetValue(ckey, out var hit) && Clock.Now - hit.At < TimeSpan.FromMinutes(5)) return hit.Data;
        var vnNow = Clock.VnNow;
        var curFirst = vnNow.Date.AddDays(-(days - 1)).ToString("yyyy-MM-dd");      // ngày đầu của kỳ hiện tại (giờ VN)
        var since = DateTimeOffset.UtcNow.AddDays(-days * 2);                         // lấy gấp đôi để so với kỳ trước
        var o = new JsonObject { ["days"] = days, ["from"] = curFirst, ["to"] = vnNow.ToString("yyyy-MM-dd") };

        var page = await Graph(HttpMethod.Get, pid, new() { ["fields"] = "id,name,followers_count,fan_count,picture.type(large){url},cover{source},link,category,about" });
        o["page"] = new JsonObject
        {
            ["id"] = page.Str("id"), ["name"] = page.Str("name"), ["followers"] = page["followers_count"]?.DeepClone() ?? page["fan_count"]?.DeepClone(),
            ["picture"] = S(page["picture"]?["data"]?["url"]), ["cover"] = S(page["cover"]?["source"]), ["link"] = page.Str("link"), ["category"] = page.Str("category"), ["about"] = page.Str("about").Trunc(200),
        };

        // ---- bài đăng + tương tác (không cần read_insights)
        var cur = new List<JsonObject>();
        int prevPosts = 0; long prevEng = 0;
        var hourEng = new double[24]; var hourN = new int[24]; var dowEng = new double[7]; var dowN = new int[7];
        var byDay = new SortedDictionary<string, long>();
        long rx = 0, cm = 0, sh = 0;
        try
        {
            var res = await Graph(HttpMethod.Get, $"{pid}/posts", new()
            {
                ["fields"] = "id,message,full_picture,created_time,permalink_url,shares,reactions.summary(total_count).limit(0),comments.summary(total_count).limit(0)",
                ["since"] = since.ToUnixTimeSeconds().ToString(), ["limit"] = "100",
            });
            foreach (var p in Arr(res["data"]).OfType<JsonObject>())
            {
                var r = p["reactions"]?["summary"]?["total_count"]?.GetValue<int>() ?? 0;
                var c = p["comments"]?["summary"]?["total_count"]?.GetValue<int>() ?? 0;
                var shr = p["shares"]?["count"]?.GetValue<int>() ?? 0;
                var at = ParseTime(p["created_time"]) + Clock.Vn;
                var eng = r + c + shr;
                hourEng[at.Hour] += eng; hourN[at.Hour]++;
                var dw = ((int)at.DayOfWeek + 6) % 7; dowEng[dw] += eng; dowN[dw]++;
                if (string.CompareOrdinal(at.ToString("yyyy-MM-dd"), curFirst) < 0) { prevPosts++; prevEng += eng; continue; }
                var local = await db.FbPosts.AsNoTracking().Where(x => x.FbId == p.Str("id")).Select(x => (int?)x.Id).FirstOrDefaultAsync();
                cur.Add(new JsonObject
                {
                    ["fb_id"] = p.Str("id"), ["id"] = local, ["message"] = p.Str("message").Trunc(160), ["picture"] = p.Str("full_picture"), ["permalink"] = p.Str("permalink_url"),
                    ["created_time"] = J.Iso(at - Clock.Vn), ["reactions"] = r, ["comments"] = c, ["shares"] = shr, ["engagement"] = eng,
                });
                rx += r; cm += c; sh += shr;
                var dk = at.ToString("yyyy-MM-dd"); byDay[dk] = byDay.GetValueOrDefault(dk) + eng;
            }
        }
        catch (ChannelError e) { o["posts_error"] = e.Message; }
        o["top_posts"] = new JsonArray(cur.OrderByDescending(x => x["engagement"]!.GetValue<int>()).Take(5).Select(x => (JsonNode)x.DeepClone()).ToArray());
        o["engagement"] = rx + cm + sh;
        o["post_count"] = cur.Count;
        o["breakdown"] = new JsonObject { ["reactions"] = rx, ["comments"] = cm, ["shares"] = sh };
        o["hours"] = new JsonArray(Enumerable.Range(0, 24).Select(h => (JsonNode)(hourN[h] == 0 ? 0 : Math.Round(hourEng[h] / hourN[h], 1))).ToArray());
        o["weekdays"] = new JsonArray(Enumerable.Range(0, 7).Select(d => (JsonNode)(dowN[d] == 0 ? 0 : Math.Round(dowEng[d] / dowN[d], 1))).ToArray());
        o["best_hours"] = new JsonArray(Enumerable.Range(0, 24).Where(h => hourN[h] > 0).OrderByDescending(h => hourEng[h] / hourN[h]).Take(3).Select(h => (JsonNode)h).ToArray());

        // ---- thống kê Facebook (cần read_insights): thử từng chỉ số — Meta đổi / ngừng chỉ số theo thời gian
        var reach = new SortedDictionary<string, long>();
        var engI = new SortedDictionary<string, long>();
        var errors = new List<string>();
        async Task Metric(string[] names, SortedDictionary<string, long> into)
        {
            foreach (var name in names)
            {
                try
                {
                    var ins = await Graph(HttpMethod.Get, $"{pid}/insights", new()
                    {
                        ["metric"] = name, ["period"] = "day",
                        ["since"] = since.ToUnixTimeSeconds().ToString(), ["until"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(),
                    });
                    foreach (var m in Arr(ins["data"]).OfType<JsonObject>())
                        foreach (var v in Arr(m["values"]).OfType<JsonObject>())
                        {
                            var d = (ParseTime(v["end_time"]) + Clock.Vn).AddDays(-1).ToString("yyyy-MM-dd");
                            into[d] = v["value"]?.GetValueKind() == JsonValueKind.Number ? v["value"]!.GetValue<long>() : 0;
                        }
                    if (into.Count > 0) return;
                    errors.Add($"{name}: Facebook trả dữ liệu rỗng");
                }
                catch (ChannelError e) { errors.Add($"{name}: {e.Message.Split(" — ")[0]}"); }
            }
        }
        await Metric(["page_total_media_view_unique", "page_impressions_unique", "page_views_total"], reach);
        await Metric(["page_post_engagements", "page_total_actions"], engI);
        var series = new JsonArray();
        long reachCur = 0, reachPrev = 0;
        foreach (var d in reach.Keys.Union(engI.Keys).Order())
        {
            if (string.CompareOrdinal(d, curFirst) < 0) { reachPrev += reach.GetValueOrDefault(d); continue; }
            reachCur += reach.GetValueOrDefault(d);
            series.Add(new JsonObject { ["day"] = d, ["reach"] = reach.Count > 0 ? reach.GetValueOrDefault(d) : null, ["engagement"] = engI.Count > 0 ? engI.GetValueOrDefault(d) : byDay.GetValueOrDefault(d) });
        }
        o["reach"] = reachCur;
        o["insights"] = reach.Count > 0;
        if (reach.Count == 0)
        {
            var perm = errors.Any(x => x.Contains("read_insights", StringComparison.OrdinalIgnoreCase) || x.Contains("(#200)") || x.Contains("(#10)") || x.Contains("permission", StringComparison.OrdinalIgnoreCase));
            o["insights_missing_permission"] = perm;
            o["insights_error"] = perm ? "Facebook từ chối vì thiếu quyền read_insights" : errors.FirstOrDefault() ?? "Facebook không trả số liệu";
            o["insights_detail"] = new JsonArray(errors.Select(x => (JsonNode)x).ToArray());
            log.LogWarning("fanpage.insights unavailable: {Err}", string.Join(" | ", errors));
            series.Clear();
            for (var i = days - 1; i >= 0; i--) { var d = vnNow.Date.AddDays(-i).ToString("yyyy-MM-dd"); series.Add(new JsonObject { ["day"] = d, ["reach"] = null, ["engagement"] = byDay.GetValueOrDefault(d) }); }
        }
        o["series"] = series;
        o["prev"] = new JsonObject { ["reach"] = reachPrev, ["engagement"] = prevEng, ["posts"] = prevPosts };

        // ---- số liệu trong CRM
        var from = Clock.Now - TimeSpan.FromDays(days);
        var ofPage = db.FbPosts.Where(q => q.PageId == pid).Select(q => q.Id);      // chỉ bài của Page đang xem
        o["pending_comments"] = await db.FbComments.CountAsync(x => !x.IsPage && x.Status == "new" && ofPage.Contains(x.PostId));
        var replied = await db.FbComments.AsNoTracking().Where(x => !x.IsPage && x.RepliedAt != null && x.CreatedTime >= from && ofPage.Contains(x.PostId)).Select(x => new { x.CreatedTime, x.RepliedAt }).ToListAsync();
        o["avg_reply_sec"] = replied.Count == 0 ? null : (long)replied.Average(x => Math.Max(0, (x.RepliedAt!.Value - x.CreatedTime).TotalSeconds));
        o["replied_count"] = replied.Count;
        o["scheduled"] = await db.FbPagePosts.CountAsync(x => x.Status == "scheduled" && x.PageId == pid);
        o["pending_approval"] = await db.FbPagePosts.CountAsync(x => x.Status == "pending" && x.PageId == pid);
        o["failed"] = await db.FbPagePosts.CountAsync(x => x.Status == "failed" && x.PageId == pid);
        var up = await db.FbPagePosts.AsNoTracking().Where(x => x.Status == "scheduled" && x.ScheduledAt > Clock.Now && x.PageId == pid).OrderBy(x => x.ScheduledAt).Take(3).ToListAsync();
        o["upcoming"] = new JsonArray(up.Select(x => (JsonNode)new JsonObject { ["id"] = x.Id, ["message"] = (x.Message ?? x.Link ?? "").Trunc(80), ["scheduled_at"] = J.Iso(x.ScheduledAt!.Value), ["kind"] = x.Kind }).ToArray());
        var waiting = await db.FbComments.AsNoTracking().Where(x => !x.IsPage && x.Status == "new" && ofPage.Contains(x.PostId)).OrderBy(x => x.CreatedTime).Select(x => (DateTime?)x.CreatedTime).FirstOrDefaultAsync();
        o["oldest_waiting"] = waiting is { } w ? J.Iso(w) : null;
        o["fetched_at"] = J.Iso(Clock.Now);
        OverviewCache[ckey] = (Clock.Now, o);
        return o;
    }

    /// <summary>Quyền của mã Trang hiện tại (debug_token).</summary>
    public async Task<(string? Name, List<string> Scopes, string? Error)> FbScopes()
    {
        try
        {
            var tok = await FbToken();
            var me = await Graph(HttpMethod.Get, "me", new() { ["fields"] = "id,name" });
            var (_, dbg, _) = await Call("facebook", HttpMethod.Get, $"{FbGraph}/debug_token?" + Qs(("input_token", tok), ("access_token", tok)));
            var scopes = Arr(dbg["data"]?["scopes"]).Select(x => S(x) ?? "").Where(x => x != "").ToList();
            return (me.Str("name"), scopes, null);
        }
        catch (Exception e) when (e is ChannelError or HttpRequestException) { return (null, [], e.Message); }
    }
}
