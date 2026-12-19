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
            var pid = (await PageId()).NullIfEmpty() ?? "me";
            var ids = MediaIds(p.Media);
            var ups = await db.Uploads.AsNoTracking().Where(u => ids.Contains(u.Id)).ToListAsync();
            ups = ids.Select(i => ups.FirstOrDefault(u => u.Id == i)).Where(u => u is not null).ToList()!;
            string? postId = null, videoId = null;
            string Url(Upload u) { try { return FileStore.Url(u); } catch (FileError e) { throw new ChannelError(e.Message); } }

            if (p.Kind == "video")
            {
                var v = ups.FirstOrDefault(u => u.Kind == "video") ?? throw new ChannelError("Chưa chọn video");
                var res = await Graph(HttpMethod.Post, $"{pid}/videos", json: new Dictionary<string, object?> { ["file_url"] = Url(v), ["description"] = p.Message ?? "" });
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
                if (!string.IsNullOrWhiteSpace(p.Message)) body["message"] = p.Message;
                postId = (await Graph(HttpMethod.Post, $"{pid}/feed", json: body)).Str("id");
            }
            else
            {
                var body = new Dictionary<string, object?> { ["message"] = p.Message ?? "" };
                if (p.Kind == "link" && !string.IsNullOrWhiteSpace(p.Link)) body["link"] = p.Link;
                if (string.IsNullOrWhiteSpace(p.Message) && body.Count == 1) throw new ChannelError("Bài viết chưa có nội dung");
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
    static readonly ConcurrentDictionary<int, (DateTime At, JsonObject Data)> OverviewCache = new();

    public async Task<JsonObject> FanpageOverview(int days, bool fresh = false)
    {
        days = Math.Clamp(days, 1, 90);
        if (!fresh && OverviewCache.TryGetValue(days, out var hit) && Clock.Now - hit.At < TimeSpan.FromMinutes(5)) return hit.Data;
        var pid = (await PageId()).NullIfEmpty() ?? "me";
        var since = DateTimeOffset.UtcNow.AddDays(-days);
        var o = new JsonObject { ["days"] = days };

        var page = await Graph(HttpMethod.Get, pid, new() { ["fields"] = "id,name,followers_count,fan_count,picture{url},link" });
        o["page"] = new JsonObject
        {
            ["id"] = page.Str("id"), ["name"] = page.Str("name"), ["followers"] = page["followers_count"]?.DeepClone() ?? page["fan_count"]?.DeepClone(),
            ["picture"] = S(page["picture"]?["data"]?["url"]), ["link"] = page.Str("link"),
        };

        // bài trong kỳ + tương tác (không cần quyền read_insights)
        var posts = new JsonArray();
        var hours = new Dictionary<int, (int Posts, long Eng)>();
        var byDay = new SortedDictionary<string, long>();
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
                var sh = p["shares"]?["count"]?.GetValue<int>() ?? 0;
                var at = ParseTime(p["created_time"]) + Clock.Vn;
                var local = await db.FbPosts.AsNoTracking().Where(x => x.FbId == p.Str("id")).Select(x => (int?)x.Id).FirstOrDefaultAsync();
                posts.Add(new JsonObject
                {
                    ["fb_id"] = p.Str("id"), ["id"] = local, ["message"] = p.Str("message").Trunc(160), ["picture"] = p.Str("full_picture"), ["permalink"] = p.Str("permalink_url"),
                    ["created_time"] = J.Iso(at - Clock.Vn), ["reactions"] = r, ["comments"] = c, ["shares"] = sh, ["engagement"] = r + c + sh,
                });
                var h = hours.GetValueOrDefault(at.Hour); hours[at.Hour] = (h.Posts + 1, h.Eng + r + c + sh);
                var dk = at.ToString("yyyy-MM-dd"); byDay[dk] = byDay.GetValueOrDefault(dk) + r + c + sh;
            }
        }
        catch (ChannelError e) { o["posts_error"] = e.Message; }
        o["top_posts"] = new JsonArray(posts.OfType<JsonObject>().OrderByDescending(x => x["engagement"]!.GetValue<int>()).Take(5).Select(x => (JsonNode)x.DeepClone()).ToArray());
        o["engagement"] = posts.OfType<JsonObject>().Sum(x => x["engagement"]!.GetValue<int>());
        o["post_count"] = posts.Count;
        o["best_hours"] = new JsonArray(hours.OrderByDescending(x => (double)x.Value.Eng / x.Value.Posts).Take(3).Select(x => (JsonNode)x.Key).ToArray());

        // thống kê của Facebook (cần quyền read_insights) — lượt tiếp cận theo ngày.
        // Meta đổi / ngừng chỉ số theo thời gian → thử từng chỉ số (mới trước, cũ sau), mỗi chỉ số một lệnh gọi riêng.
        var series = new JsonArray();
        var reach = new SortedDictionary<string, long>();
        var eng = new SortedDictionary<string, long>();
        var errors = new List<string>();
        var tried = new List<string>();
        async Task Metric(string[] names, SortedDictionary<string, long> into)
        {
            foreach (var name in names)
            {
                tried.Add(name);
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
        await Metric(["page_post_engagements", "page_total_actions"], eng);
        foreach (var d in reach.Keys.Union(eng.Keys).Order())
            series.Add(new JsonObject { ["day"] = d, ["reach"] = reach.Count > 0 ? reach.GetValueOrDefault(d) : null, ["engagement"] = eng.Count > 0 ? eng.GetValueOrDefault(d) : null });
        o["reach"] = reach.Values.Sum();
        o["insights"] = reach.Count > 0;
        if (reach.Count == 0)
        {
            var perm = errors.Any(x => x.Contains("read_insights", StringComparison.OrdinalIgnoreCase) || x.Contains("(#200)") || x.Contains("(#10)") || x.Contains("permission", StringComparison.OrdinalIgnoreCase));
            o["insights_missing_permission"] = perm;
            o["insights_error"] = perm ? "Facebook từ chối vì thiếu quyền read_insights" : errors.FirstOrDefault() ?? "Facebook không trả số liệu";
            o["insights_detail"] = new JsonArray(errors.Select(x => (JsonNode)x).ToArray());
            log.LogWarning("fanpage.insights unavailable: {Err}", string.Join(" | ", errors));
            foreach (var (d, v) in byDay) series.Add(new JsonObject { ["day"] = d, ["reach"] = null, ["engagement"] = v });
        }
        o["series"] = series;

        // số liệu trong CRM
        var from = Clock.Now - TimeSpan.FromDays(days);
        o["pending_comments"] = await db.FbComments.CountAsync(x => !x.IsPage && x.Status == "new");
        var replied = await db.FbComments.AsNoTracking().Where(x => !x.IsPage && x.RepliedAt != null && x.CreatedTime >= from).Select(x => new { x.CreatedTime, x.RepliedAt }).ToListAsync();
        o["avg_reply_sec"] = replied.Count == 0 ? null : (long)replied.Average(x => Math.Max(0, (x.RepliedAt!.Value - x.CreatedTime).TotalSeconds));
        o["scheduled"] = await db.FbPagePosts.CountAsync(x => x.Status == "scheduled");
        o["pending_approval"] = await db.FbPagePosts.CountAsync(x => x.Status == "pending");
        o["failed"] = await db.FbPagePosts.CountAsync(x => x.Status == "failed");
        o["fetched_at"] = J.Iso(Clock.Now);
        OverviewCache[days] = (Clock.Now, o);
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
