using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Omini.Shared.Data;
using Omini.Shared.Domain;
using Omini.Shared.Web;

namespace Omini.Conversations;

/// <summary>Bài viết & bình luận Fanpage: đồng bộ, nhận qua webhook feed, phân bổ (fbposts.py).</summary>
public partial class OmniCore
{
    static readonly HashSet<string> PostItems = ["status", "post", "photo", "video", "share", "album", "link"];
    public static readonly string[] OpenComment = ["new"]; // trạng thái còn chờ nhân viên trả lời

    /// <summary>Webhook gửi giây unix; Graph API gửi '2026-12-06T10:00:00+0000'.</summary>
    public static DateTime ParseTime(JsonNode? v)
    {
        if (v is null) return Clock.Now;
        if (v.GetValueKind() == JsonValueKind.Number) return Clock.FromUnixMs((long)v.GetValue<double>() * 1000);
        var s = v.GetValue<string>();
        if (s == "") return Clock.Now;
        if (s.All(char.IsDigit)) return Clock.FromUnixMs(long.Parse(s) * 1000);
        if (s.Length > 5 && (s[^5] == '+' || s[^5] == '-') && s[^3] != ':') s = s[..^2] + ":" + s[^2..];
        return DateTimeOffset.TryParse(s.Replace("Z", "+00:00"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d)
            ? DateTime.SpecifyKind(d.UtcDateTime, DateTimeKind.Unspecified) : Clock.Now;
    }

    public async Task<string?> PageId() => (await CurPage())?.PageId;

    public async Task<JsonObject> Graph(HttpMethod method, string path, Dictionary<string, string?>? qs = null, object? json = null)
    {
        var p = new Dictionary<string, string?>(qs ?? []) { ["access_token"] = await FbToken() };
        var url = $"{FbGraph}/{path}?" + Qs(p.Select(kv => (kv.Key, kv.Value)).ToArray());
        var (st, data, _) = await Call("facebook", method, url, json is null ? null : JsonBody(json));
        if (st >= 400 || data.ContainsKey("error"))
        {
            var err = data["error"] as JsonObject ?? [];
            var msg = S(err["message"]) ?? $"HTTP {st}";
            if (err.Int("code") is 10 or 200 || msg.Contains("permission", StringComparison.OrdinalIgnoreCase))
                msg += " — Page Access Token cần thêm quyền pages_read_engagement, pages_read_user_content, pages_manage_engagement";
            throw new ChannelError($"Facebook: {msg}");
        }
        return data;
    }

    const string PostFields = "id,message,full_picture,permalink_url,created_time,updated_time,attachments{media_type,type,target{id},media}";

    /// <summary>Bài video / reels → (video, id video). Các loại khác → (photo|album|link..., null).</summary>
    static (string? Type, string? VideoId) PostMedia(JsonObject p)
    {
        var a = Arr(p["attachments"]?["data"]).OfType<JsonObject>().FirstOrDefault();
        if (a is null) return (null, null);
        var mt = S(a["media_type"]) ?? S(a["type"]);
        var isVideo = mt is not null && (mt.Contains("video") || mt == "reel");
        return (isVideo ? "video" : mt, isVideo ? S(a["target"]?["id"]) : null);
    }

    async Task<FbPost> UpsertPost(string fbId, string? message = null, string? picture = null, string? permalink = null, JsonNode? created = null,
        string? mediaType = null, string? videoId = null, JsonNode? updated = null)
    {
        var post = await db.FbPosts.FirstOrDefaultAsync(p => p.FbId == fbId);
        if (post is null)
        {
            post = new FbPost { FbId = fbId, CreatedTime = ParseTime(created), CreatedAt = Clock.Now, PageId = fbId.Contains('_') ? fbId.Split('_')[0] : await PageId() };
            db.FbPosts.Add(post);
        }
        if (message is not null) post.Message = message;
        if (!string.IsNullOrEmpty(picture)) post.Picture = picture;
        if (!string.IsNullOrEmpty(permalink)) post.Permalink = permalink;
        if (mediaType is not null) post.MediaType = mediaType;
        if (!string.IsNullOrEmpty(videoId)) post.VideoId = videoId;
        if (updated is not null) post.FbUpdatedAt = ParseTime(updated);
        await db.SaveChangesAsync();
        if (!string.IsNullOrEmpty(videoId) && await db.FbPagePosts.FirstOrDefaultAsync(x => x.FbVideoId == videoId && x.FbPostId == null) is { } pp)
        {
            pp.FbPostId = fbId; post.OwnerId ??= pp.AssigneeId;
            await db.SaveChangesAsync();
        }
        return post;
    }

    async Task<FbPost> EnsurePost(string fbId)
    {
        if (await db.FbPosts.FirstOrDefaultAsync(p => p.FbId == fbId) is { } post) return post;
        JsonObject data = [];
        try { data = await Graph(HttpMethod.Get, fbId, new() { ["fields"] = PostFields }); }
        catch (Exception e) { log.LogWarning("cannot fetch post {Id}: {Err}", fbId, e.Message); }
        var (mt, vid) = PostMedia(data);
        return await UpsertPost(fbId, S(data["message"]), S(data["full_picture"]), S(data["permalink_url"]), data["created_time"], mt, vid, data["updated_time"]);
    }

    async Task<FbComment?> UpsertComment(FbPost post, string fbId, string? parentFbId, string? fromId, string? fromName, string? message,
        JsonNode? created, string? attachment = null, string? attachmentType = null)
    {
        var c = await db.FbComments.FirstOrDefaultAsync(x => x.FbId == fbId);
        if (c is not null)
        {   // sửa bình luận, hoặc trả lời đã lưu khi gửi từ CRM
            if (message is not null) c.Message = message;
            if (attachment is not null && (c.Attachment is null || c.Attachment.StartsWith("http")) && !c.IsPage)
            { c.Attachment = await LocalAttachment(attachment, attachmentType); c.AttachmentType = attachmentType; }
            return c;
        }
        var pid = await PageId();
        var isPage = !string.IsNullOrEmpty(pid) && fromId == pid;
        FbComment? parent = null;
        if (parentFbId == post.FbId) parentFbId = null; // bình luận gốc
        if (parentFbId is not null) parent = await db.FbComments.FirstOrDefaultAsync(x => x.FbId == parentFbId);
        if (!isPage && attachment is not null) attachment = await LocalAttachment(attachment, attachmentType);
        c = new FbComment
        {
            FbId = fbId, PostId = post.Id, ParentFbId = parentFbId, FromId = fromId,
            FromName = fromName.NullIfEmpty() ?? (isPage ? "Trang" : "Người dùng Facebook"), Message = message, Attachment = attachment?.Trunc(1000), AttachmentType = attachmentType,
            CreatedTime = ParseTime(created), IsPage = isPage, Status = isPage ? "replied" : "new", CreatedAt = Clock.Now,
        };
        if (!isPage)
            // giao cho người đang xử lý chuỗi: người được giao bình luận cha, người phụ trách bài, hoặc (ACD bật) nhân viên rảnh nhất
            c.AssigneeId = parent?.AssigneeId ?? post.OwnerId ?? await AutoAgent();
        else if (parent is { Status: "new" })
        {
            parent.Status = "replied"; // Trang trả lời trực tiếp trên Facebook
            parent.RepliedAt = c.CreatedTime;
        }
        db.FbComments.Add(c);
        await db.SaveChangesAsync();
        if (!isPage) await AutoReply(c);
        return c;
    }

    async Task<int?> AutoAgent()
    {
        var c = await Cfg();
        if (!RoutingCfg.MayDispatch(c)) return null;
        var agents = await db.Users.Where(u => u.Active && u.AcceptChats).ToListAsync();
        if (c.Get("routing_require_online") == "1") agents = agents.Where(u => u.Presence == "online").ToList();
        if (agents.Count == 0) return null;
        var pending = await db.FbComments.Where(x => OpenComment.Contains(x.Status) && x.AssigneeId != null).GroupBy(x => x.AssigneeId!.Value)
            .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        return agents.OrderBy(u => pending.GetValueOrDefault(u.Id)).ThenBy(u => u.LastAssignedAt ?? DateTime.MinValue).ThenBy(u => u.Id).First().Id;
    }

    /// <summary>Xử lý `changes` (field = feed) trong một entry webhook của Trang.</summary>
    public async Task HandleFeed(JsonObject entry)
    {
        var pid = S(entry["id"]) ?? "";
        if (pid != "" && await db.FbPages.AnyAsync(x => x.PageId == pid)) await UsePage(pid); // webhook của Page nào dùng mã của Page đó
        foreach (var ch in Arr(entry["changes"]).OfType<JsonObject>())
        {
            if (S(ch["field"]) != "feed") continue;
            var v = ch["value"] as JsonObject ?? [];
            var (item, verb) = (S(v["item"]), S(v["verb"]));
            var frm = v["from"] as JsonObject ?? [];
            try
            {
                if (item is not null && PostItems.Contains(item) && S(v["post_id"]) is { Length: > 0 } postId)
                {
                    if (pid != "" && S(frm["id"]) is { Length: > 0 } fid && fid != pid) continue; // khách đăng lên tường Trang — không theo dõi
                    if (verb == "remove")
                    {
                        if (await db.FbPosts.FirstOrDefaultAsync(p => p.FbId == postId) is { } post)
                        {
                            db.FbComments.RemoveRange(db.FbComments.Where(x => x.PostId == post.Id));
                            db.FbPosts.Remove(post);
                        }
                    }
                    else
                        await UpsertPost(postId, S(v["message"]), item == "photo" ? S(v["link"]) : null, S(v["post"]?["permalink_url"]), v["created_time"],
                            item == "video" ? "video" : item, item == "video" ? S(v["video_id"]) : null);
                }
                else if (item == "reaction" && S(v["comment_id"]) is { Length: > 0 } rcid)
                {
                    // khách / Trang thả cảm xúc vào bình luận → lấy lại số cảm xúc của bình luận đó
                    if (await db.FbComments.FirstOrDefaultAsync(x => x.FbId == rcid) is { } rc) await RefreshReactions([rc]);
                }
                else if (item == "comment" && S(v["comment_id"]) is { Length: > 0 } cid)
                {
                    if (verb == "remove")
                    {
                        if (await db.FbComments.FirstOrDefaultAsync(x => x.FbId == cid) is { } c) c.Status = "removed";
                    }
                    else if (verb is "hide" or "unhide")
                    {
                        if (await db.FbComments.FirstOrDefaultAsync(x => x.FbId == cid) is { } c) c.Status = verb == "hide" ? "hidden" : "new";
                    }
                    else
                    {
                        var post = await EnsurePost(S(v["post_id"])!);
                        await UpsertComment(post, cid, S(v["parent_id"]), S(frm["id"]), S(frm["name"]), S(v["message"]), v["created_time"],
                            S(v["photo"]).NullIfEmpty() ?? S(v["video"]), S(v["photo"]).NullIfEmpty() is not null ? "photo" : S(v["video"]).NullIfEmpty() is not null ? "video" : null);
                    }
                }
                await db.SaveChangesAsync();
            }
            catch (Exception e)
            {
                log.LogError(e, "feed change failed: {V}", v.ToJsonString());
                db.ChangeTracker.Clear();
            }
        }
        poke.Send("fb");
    }

    public async Task<Dictionary<string, object?>> SyncFacebook(int limitPosts = 25)
    {
        var me = await Graph(HttpMethod.Get, "me", new() { ["fields"] = "id,name" });
        var posts = Arr((await Graph(HttpMethod.Get, "me/posts", new() { ["fields"] = PostFields, ["limit"] = limitPosts.ToString() }))["data"]);
        int nPosts = 0, nComments = 0;
        foreach (var p in posts.OfType<JsonObject>())
        {
            var (pmt, pvid) = PostMedia(p);
            var post = await UpsertPost(S(p["id"])!, S(p["message"]), S(p["full_picture"]), S(p["permalink_url"]), p["created_time"], pmt, pvid, p["updated_time"]);
            nPosts++;
            string? after = null;
            for (var i = 0; i < 10; i++) // tối đa 1000 bình luận mỗi bài
            {
                var qs = new Dictionary<string, string?>
                {
                    ["fields"] = "id,message,from,created_time,parent{id},attachment{type,url,media}", ["filter"] = "stream",
                    ["order"] = "chronological", ["limit"] = "100", ["after"] = after,
                };
                var res = await Graph(HttpMethod.Get, $"{S(p["id"])}/comments", qs);
                foreach (var c in Arr(res["data"]).OfType<JsonObject>())
                {
                    var frm = c["from"] as JsonObject ?? [];
                    var (au, at) = AttachmentOf(c["attachment"] as JsonObject);
                    await UpsertComment(post, S(c["id"])!, S(c["parent"]?["id"]), S(frm["id"]), S(frm["name"]), S(c["message"]), c["created_time"], au, at);
                    nComments++;
                }
                after = S(res["paging"]?["cursors"]?["after"]);
                if (res["paging"]?["next"] is null) break;
            }
            await db.SaveChangesAsync();
            try { await RefreshReactions(await db.FbComments.Where(x => x.PostId == post.Id && !x.FbId.StartsWith("local-")).ToListAsync()); }
            catch (ChannelError e) { log.LogWarning("reactions {Post}: {Err}", post.FbId, e.Message); }
        }
        await db.SaveChangesAsync();
        return new() { ["page"] = S(me["name"]), ["posts"] = nPosts, ["comments"] = nComments };
    }

    /// <summary>Thêm bản ghi bình luận trả lời của Trang (sau khi đăng lên Facebook).</summary>
    public FbComment AddPageReply(FbComment c, string? newFbId, string text, User user, string? pageId, string? attachment = null, string? attachmentType = null)
    {
        var now = Clock.Now;
        var r = new FbComment
        {
            FbId = newFbId.NullIfEmpty() ?? $"local-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0}", PostId = c.PostId,
            ParentFbId = c.ParentFbId ?? c.FbId, FromId = pageId, FromName = "Trang", Message = text, CreatedTime = now, IsPage = true,
            Attachment = attachment?.Trunc(1000), AttachmentType = attachmentType,
            Status = "replied", RepliedBy = user.Id, CreatedAt = now,
        };
        db.FbComments.Add(r);
        c.Status = "replied"; c.RepliedBy = user.Id; c.RepliedAt = now;
        c.AssigneeId ??= user.Id;
        return r;
    }

    /// <summary>Ảnh hiển thị được của đính kèm bình luận (ảnh, sticker, GIF) hoặc liên kết video.</summary>
    public static (string? Url, string? Type) AttachmentOf(JsonObject? a)
    {
        if (a is null) return (null, null);
        var type = S(a["type"]);
        var img = S(a["media"]?["image"]?["src"]);
        if (type is "video_inline" or "video" or "video_autoplay") return (S(a["media"]?["source"]).NullIfEmpty() ?? S(a["url"]), "video");
        return (img.NullIfEmpty() ?? S(a["url"]), type switch { "sticker" => "sticker", "animated_image_share" or "animated_image_autoplay" or "animated_image_video" => "animated_image", null => null, _ => "photo" });
    }

    /// <summary>Lưu bản sao ảnh / sticker / GIF khách bình luận vào uploads/facebook/comments (link ảnh của Facebook hết hạn sau vài ngày).
    /// Video giữ liên kết gốc. Không tải được thì giữ liên kết gốc.</summary>
    async Task<string> LocalAttachment(string url, string? type)
    {
        if (!url.StartsWith("http") || type == "video") return url.Trunc(1000);
        var up = await Omini.Shared.Files.FileStore.FetchRemote(db, Http, log, url, null, null, null, type ?? "image", Omini.Shared.Files.FileStore.Folder("facebook-comment"));
        return up is null ? url.Trunc(1000) : Omini.Shared.Files.FileStore.RelUrl(up);
    }

    // ------------------------------------------------------------------ đồng bộ tăng dần (mỗi 10 giây khi có người xem, 1 phút chạy nền)
    static readonly SemaphoreSlim PollLock = new(1, 1);
    static DateTime _lastPoll = DateTime.MinValue, _backoffUntil = DateTime.MinValue;

    /// <summary>
    /// Lấy bài mới + bình luận mới: 1 lệnh gọi danh sách 10 bài gần nhất (kèm updated_time), chỉ gọi tiếp bình luận
    /// của bài có updated_time đổi (Facebook đổi khi có bình luận mới) → ít lệnh gọi, không vượt giới hạn API.
    /// Trả về null nếu bỏ qua (chưa kết nối / vừa đồng bộ / đang tạm nghỉ vì Facebook báo giới hạn).
    /// </summary>
    public async Task<Dictionary<string, object?>?> PollFacebook(TimeSpan minGap)
    {
        var now = Clock.Now;
        if (now < _backoffUntil || now - _lastPoll < minGap) return null;
        var pages = await Pages(true);
        if (pages.Count == 0) return null;
        if (!await PollLock.WaitAsync(0)) return null;
        try
        {
            _lastPoll = now;
            int newPosts = 0, newComments = 0;
            var errors = new List<string>();
            foreach (var pg in pages)
            {
                try
                {
                    await UsePage(pg.PageId);
                    var (np, nc) = await PollPage();
                    newPosts += np; newComments += nc;
                    if (pg.CheckError is not null) { await db.FbPages.Where(x => x.Id == pg.Id).ExecuteUpdateAsync(x => x.SetProperty(y => y.CheckError, (string?)null)); }
                }
                catch (ChannelError e)
                {
                    // giới hạn gọi API (#4, #17, #32, #613) → nghỉ 5 phút
                    if (System.Text.RegularExpressions.Regex.IsMatch(e.Message, @"\(#(4|17|32|613)\)|limit", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                        _backoffUntil = Clock.Now + TimeSpan.FromMinutes(5);
                    log.LogWarning("fb.poll {Page} failed: {Err}", pg.Name, e.Message);
                    errors.Add($"{pg.Name}: {e.Message}");
                    var msg = e.Message.Trunc(480);
                    await db.FbPages.Where(x => x.Id == pg.Id).ExecuteUpdateAsync(x => x.SetProperty(y => y.CheckError, msg).SetProperty(y => y.CheckedAt, Clock.Now));
                }
            }
            _page = null;
            if (newPosts + newComments > 0)
            {
                poke.Send("fb");
                log.LogInformation("fb.poll new_posts={P} new_comments={C}", newPosts, newComments);
            }
            var r = new Dictionary<string, object?>() { ["new_posts"] = newPosts, ["new_comments"] = newComments, ["pages"] = pages.Count };
            if (errors.Count > 0) r["error"] = string.Join(" | ", errors);
            return r;
        }
        finally { PollLock.Release(); }
    }

    /// <summary>Đồng bộ bài + bình luận mới của Page hiện tại (UsePage).</summary>
    async Task<(int NewPosts, int NewComments)> PollPage()
    {
        int newPosts = 0, newComments = 0;
        var res = await Graph(HttpMethod.Get, "me/posts", new() { ["fields"] = PostFields, ["limit"] = "10" });
        foreach (var p in Arr(res["data"]).OfType<JsonObject>())
        {
            var fbId = S(p["id"]);
            if (fbId is null) continue;
            var before = await db.FbPosts.AsNoTracking().Where(x => x.FbId == fbId).Select(x => new { x.FbUpdatedAt }).FirstOrDefaultAsync();
            var updated = p["updated_time"] is null ? (DateTime?)null : ParseTime(p["updated_time"]);
            if (before is not null && before.FbUpdatedAt == updated) continue; // không có gì mới
            var (mt, vid) = PostMedia(p);
            var post = await UpsertPost(fbId, S(p["message"]), S(p["full_picture"]), S(p["permalink_url"]), p["created_time"], mt, vid, p["updated_time"]);
            if (before is null) newPosts++;
            var cs = await Graph(HttpMethod.Get, $"{fbId}/comments", new()
            {
                ["fields"] = "id,message,from,created_time,parent{id},attachment{type,url,media}", ["filter"] = "stream",
                ["order"] = "reverse_chronological", ["limit"] = "50",
            });
            foreach (var c in Arr(cs["data"]).OfType<JsonObject>().Reverse())
            {
                var cid = S(c["id"])!;
                var exists = await db.FbComments.AnyAsync(x => x.FbId == cid);
                var frm = c["from"] as JsonObject ?? [];
                var (au, at) = AttachmentOf(c["attachment"] as JsonObject);
                await UpsertComment(post, cid, S(c["parent"]?["id"]), S(frm["id"]), S(frm["name"]), S(c["message"]), c["created_time"], au, at);
                if (!exists) newComments++;
            }
            await db.SaveChangesAsync();
        }
        // cảm xúc (thích / tim...) khách thả vào bình luận gần đây — Facebook không đổi updated_time của bài khi có cảm xúc nên phải hỏi lại
        try
        {
            var ids = Arr(res["data"]).OfType<JsonObject>().Select(x => S(x["id"])).Where(x => x is not null).ToList();
            var since = Clock.Now.AddDays(-3);
            var recent = await db.FbComments.Where(c => c.Status != "removed" && !c.FbId.StartsWith("local-") && c.CreatedTime >= since
                && db.FbPosts.Any(p => p.Id == c.PostId && ids.Contains(p.FbId))).OrderByDescending(c => c.CreatedTime).Take(100).ToListAsync();
            if (recent.Count > 0) await RefreshReactions(recent);
        }
        catch (ChannelError e) { log.LogWarning("fb.poll reactions: {Err}", e.Message); }
        return (newPosts, newComments);
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Src, DateTime At)> VideoSrc = new();

    /// <summary>Link phát video của bài (link CDN Facebook có hạn → lấy mới, nhớ 20 phút).</summary>
    public async Task<(string? Source, string? Picture)> PostVideo(FbPost post)
    {
        var vid = post.VideoId;
        await UsePage(post.PageId);
        if (vid is null)
        {
            var d = await Graph(HttpMethod.Get, post.FbId, new() { ["fields"] = "attachments{media_type,type,target{id},media}" });
            (_, vid) = PostMedia(d);
            if (vid is null) return (null, null);
            post.VideoId = vid; post.MediaType = "video";
            await db.SaveChangesAsync();
        }
        if (VideoSrc.TryGetValue(vid, out var hit) && Clock.Now - hit.At < TimeSpan.FromMinutes(20)) return (hit.Src, post.Picture);
        var v = await Graph(HttpMethod.Get, vid, new() { ["fields"] = "source,picture" });
        var src = S(v["source"]);
        if (src is not null) VideoSrc[vid] = (src, Clock.Now);
        return (src, post.Picture ?? S(v["picture"]));
    }

    public static readonly string[] ReactionTypes = ["LIKE", "LOVE", "CARE", "HAHA", "WOW", "SAD", "ANGRY"];

    /// <summary>Lấy số cảm xúc (theo loại) + cảm xúc của Trang cho các bình luận — 50 bình luận mỗi lệnh gọi Graph.</summary>
    public async Task<int> RefreshReactions(IEnumerable<FbComment> comments)
    {
        var list = comments.Where(c => !c.FbId.StartsWith("local-") && c.Status != "removed").ToList();
        if (list.Count > 0) await UsePageOfPost(list[0].PostId);
        var fields = "reactions.limit(0).summary(true).as(r_all)," + string.Join(",", ReactionTypes.Select(t => $"reactions.type({t}).limit(0).summary(total_count).as(r_{t.ToLowerInvariant()})"));
        var changed = 0;
        foreach (var chunk in list.Chunk(50))
        {
            var res = await Graph(HttpMethod.Get, "", new() { ["ids"] = string.Join(",", chunk.Select(c => c.FbId)), ["fields"] = fields });
            foreach (var c in chunk)
            {
                if (res[c.FbId] is not JsonObject o) continue;
                var counts = new Dictionary<string, int>();
                foreach (var t in ReactionTypes)
                    if (o[$"r_{t.ToLowerInvariant()}"]?["summary"]?["total_count"]?.GetValue<int>() is int n && n > 0) counts[t] = n;
                var total = o["r_all"]?["summary"]?["total_count"]?.GetValue<int>() ?? counts.Values.Sum();
                var mine = S(o["r_all"]?["summary"]?["viewer_reaction"]);
                var json = counts.Count > 0 ? JsonSerializer.Serialize(counts) : null;
                if (json != c.Reactions || total != c.ReactionTotal || mine != (c.PageReaction)) { changed++; c.ReactionChangedAt = Clock.Now; }
                c.Reactions = json; c.ReactionTotal = total; c.PageReaction = mine is null or "NONE" ? null : mine; c.ReactionsAt = Clock.Now;
            }
        }
        await db.SaveChangesAsync();
        if (changed > 0) poke.Send("fb");
        return changed;
    }

    /// <summary>Trang thích / bỏ thích bình luận (Graph API chỉ cho Trang thả "Thích", không thả được các cảm xúc khác).</summary>
    public async Task SetPageLike(FbComment c, bool like)
    {
        if (c.FbId.StartsWith("local-")) throw new ChannelError("Bình luận chưa có trên Facebook");
        await UsePageOfPost(c.PostId);
        await Graph(like ? HttpMethod.Post : HttpMethod.Delete, $"{c.FbId}/likes");
        var counts = string.IsNullOrEmpty(c.Reactions) ? [] : JsonSerializer.Deserialize<Dictionary<string, int>>(c.Reactions) ?? [];
        var had = c.PageReaction == "LIKE";
        if (like && !had) { counts["LIKE"] = counts.GetValueOrDefault("LIKE") + 1; c.ReactionTotal++; }
        if (!like && had) { counts["LIKE"] = Math.Max(0, counts.GetValueOrDefault("LIKE") - 1); if (counts["LIKE"] == 0) counts.Remove("LIKE"); c.ReactionTotal = Math.Max(0, c.ReactionTotal - 1); }
        c.Reactions = counts.Count > 0 ? JsonSerializer.Serialize(counts) : null;
        c.PageReaction = like ? "LIKE" : null; c.ReactionChangedAt = Clock.Now;
        await db.SaveChangesAsync();
        poke.Send("fb");
    }
}
