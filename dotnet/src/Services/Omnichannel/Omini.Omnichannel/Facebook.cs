using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Omini.Conversations;
using Omini.Shared.Data;
using Omini.Shared.Domain;
using Omini.Shared.Files;
using Omini.Shared.Web;

namespace Omini.Omnichannel;

public record AssignIn(int? AssigneeId);
public record BulkAssignIn(List<int>? Ids, int? AssigneeId);
public record ReplyIn(string? Text, int? UploadId = null, string? Sticker = null);

/// <summary>Bài viết & bình luận Fanpage (/api/fb/*) — fbposts.py.</summary>
public static class FacebookApi
{
    static readonly string[] Open = OmniCore.OpenComment;

    static IQueryable<FbPost> Visible(AppDb db, User user)
    {
        var s = db.FbPosts.AsNoTracking();
        if (!user.SeesAll())
        {
            var mine = db.FbComments.Where(c => c.AssigneeId == user.Id).Select(c => c.PostId);
            s = s.Where(p => p.OwnerId == user.Id || mine.Contains(p.Id));
        }
        return s;
    }

    static async Task CanHandle(FbComment c, User user, AppDb db)
    {
        if (user.SeesAll() || c.AssigneeId == user.Id) return;
        var post = await db.FbPosts.FindAsync(c.PostId);
        if (post is not null && post.OwnerId == user.Id && c.AssigneeId is null) return;
        throw ApiError.Forbidden("Bình luận này chưa được giao cho bạn");
    }

    static void Lead(User user) => user.RequireLead("Chỉ quản lý hoặc trưởng nhóm được phân bổ");

    static JsonObject CommentDict(FbComment c, Dictionary<int, string> nm)
    {
        var d = J.Merge(c, new { assignee_name = nm.Get(c.AssigneeId), replied_by_name = nm.Get(c.RepliedBy) });
        try { d["reactions"] = string.IsNullOrEmpty(c.Reactions) ? null : JsonNode.Parse(c.Reactions); } catch { d["reactions"] = null; }
        return d;
    }

    /// <summary>Bộ sticker kèm theo (wwwroot/stickers) — tên tệp không đuôi.</summary>
    static readonly System.Text.RegularExpressions.Regex StickerName = new("^[a-z0-9-]{1,40}$");

    static async Task<Dictionary<int, Dictionary<string, int>>> PostStats(AppDb db, List<int> ids, User user)
    {
        if (ids.Count == 0) return [];
        var rows = await db.FbComments.Where(c => ids.Contains(c.PostId) && !c.IsPage)
            .Select(c => new { c.PostId, c.Status, c.AssigneeId }).ToListAsync();
        return ids.ToDictionary(i => i, i =>
        {
            var r = rows.Where(x => x.PostId == i).ToList();
            var p = r.Where(x => Open.Contains(x.Status)).ToList();
            return new Dictionary<string, int>
            {
                ["comments"] = r.Count, ["pending"] = p.Count, ["unassigned"] = p.Count(x => x.AssigneeId is null),
                ["mine"] = p.Count(x => x.AssigneeId == user.Id),
            };
        });
    }

    static async Task<FbComment> Target(int cid, User user, AppDb db)
    {
        var c = await db.FbComments.FindAsync(cid) ?? throw ApiError.NotFound("Không tìm thấy bình luận");
        await CanHandle(c, user, db);
        return c;
    }

    public static void Map(RouteGroupBuilder api)
    {
        var fb = api.MapGroup("/fb");

        fb.MapGet("/counts", async (HttpContext ctx, AppDb db) =>
        {
            var user = await ctx.CurrentUser(db);
            var q = db.FbComments.Where(c => Open.Contains(c.Status) && !c.IsPage);
            var mine = await q.CountAsync(c => c.AssigneeId == user.Id);
            var unassigned = user.SeesAll() ? await q.CountAsync(c => c.AssigneeId == null) : 0;
            return new { mine, unassigned, badge = mine + unassigned };
        });

        fb.MapGet("/posts", async (HttpContext ctx, AppDb db, string? filter, string? q, string? page) =>
        {
            var user = await ctx.CurrentUser(db);
            var s = Visible(db, user);
            if (!string.IsNullOrEmpty(page) && page != "all") s = s.Where(p => p.PageId == page);
            if (!string.IsNullOrEmpty(q)) s = s.Where(p => EF.Functions.ILike(p.Message!, $"%{q}%"));
            if (filter == "unowned") s = s.Where(p => p.OwnerId == null);
            else if (filter == "mine")
            {
                var mine = db.FbComments.Where(c => c.AssigneeId == user.Id).Select(c => c.PostId);
                s = s.Where(p => p.OwnerId == user.Id || mine.Contains(p.Id));
            }
            var posts = await s.OrderByDescending(p => p.CreatedTime).Take(200).ToListAsync();
            var stats = await PostStats(db, posts.Select(p => p.Id).ToList(), user);
            var nm = await db.UserNames();
            var outp = new List<JsonObject>();
            foreach (var p in posts)
            {
                var d = J.Obj(p);
                foreach (var (k, v) in stats.GetValueOrDefault(p.Id) ?? []) d[k] = v;
                d["owner_name"] = nm.Get(p.OwnerId);
                if (filter == "pending" && (d["pending"]?.GetValue<int>() ?? 0) == 0) continue;
                outp.Add(d);
            }
            return outp;
        });

        fb.MapGet("/posts/{pid:int}", async (int pid, HttpContext ctx, AppDb db) =>
        {
            var user = await ctx.CurrentUser(db);
            var post = await db.FbPosts.FindAsync(pid) ?? throw ApiError.NotFound("Không tìm thấy bài viết");
            var full = user.SeesAll() || post.OwnerId == user.Id;
            var cs = await db.FbComments.AsNoTracking().Where(c => c.PostId == pid).OrderBy(c => c.CreatedTime).ToListAsync();
            if (!full)
            {
                var mine = cs.Where(c => c.AssigneeId == user.Id).Select(c => c.FbId).ToHashSet();
                if (mine.Count == 0) throw ApiError.Forbidden("Bạn không được giao bài viết này");
                var keep = new HashSet<string>(mine);
                foreach (var c in cs) if (mine.Contains(c.FbId) && c.ParentFbId is not null) keep.Add(c.ParentFbId);
                cs = cs.Where(c => keep.Contains(c.FbId) || (c.ParentFbId is not null && keep.Contains(c.ParentFbId))).ToList();
            }
            var nm = await db.UserNames();
            var d = J.Obj(post);
            foreach (var (k, v) in (await PostStats(db, [pid], user)).GetValueOrDefault(pid) ?? []) d[k] = v;
            d["owner_name"] = nm.Get(post.OwnerId);
            d["comments"] = new JsonArray(cs.Select(c => (JsonNode)CommentDict(c, nm)).ToArray());
            d["full_access"] = full;
            return d;
        });

        fb.MapPatch("/posts/{pid:int}", async (int pid, AssignIn data, HttpContext ctx, AppDb db) =>
        {
            var user = await ctx.CurrentUser(db);
            Lead(user);
            var applyExisting = ctx.Request.Query["apply_existing"].ToString().ToLowerInvariant() is not ("0" or "false" or "f" or "no" or "n" or "off");
            var post = await db.FbPosts.FindAsync(pid) ?? throw ApiError.NotFound("Not Found");
            post.OwnerId = data.AssigneeId;
            var n = 0;
            if (applyExisting && data.AssigneeId is int aid && aid != 0)
                foreach (var c in await db.FbComments.Where(c => c.PostId == pid && c.AssigneeId == null && !c.IsPage && Open.Contains(c.Status)).ToListAsync())
                {
                    c.AssigneeId = aid;
                    n++;
                }
            await db.SaveChangesAsync();
            return new { ok = true, assigned_comments = n };
        });

        fb.MapGet("/comments", async (HttpContext ctx, AppDb db, string? scope, string? page) =>
        {
            var user = await ctx.CurrentUser(db);
            scope ??= "pending";
            var s = db.FbComments.AsNoTracking().Where(c => !c.IsPage);
            if (!string.IsNullOrEmpty(page) && page != "all") s = s.Where(c => db.FbPosts.Any(p => p.Id == c.PostId && p.PageId == page));
            if (scope != "all") s = s.Where(c => Open.Contains(c.Status));
            if (scope == "unassigned")
            {
                Lead(user);
                s = s.Where(c => c.AssigneeId == null);
            }
            else if (scope == "mine" || !user.SeesAll()) s = s.Where(c => c.AssigneeId == user.Id);
            var cs = await s.OrderByDescending(c => c.CreatedTime).Take(300).ToListAsync();
            var pids = cs.Select(c => c.PostId).Distinct().ToList();
            var posts = await db.FbPosts.AsNoTracking().Where(p => pids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
            var nm = await db.UserNames();
            return cs.Select(c =>
            {
                var d = CommentDict(c, nm);
                var p = posts.GetValueOrDefault(c.PostId);
                d["post"] = p is null ? null : J.Node(new { id = p.Id, message = (p.Message ?? "").Trunc(200), picture = p.Picture, page_id = p.PageId });
                return d;
            }).ToList();
        });

        // ngữ cảnh để xử lý một bình luận: bài viết, cả chuỗi trả lời, hồ sơ & lịch sử bình luận của khách
        fb.MapGet("/comments/{cid:int}/context", async (int cid, HttpContext ctx, AppDb db) =>
        {
            var user = await ctx.CurrentUser(db);
            var c = await Target(cid, user, db);
            var nm = await db.UserNames();
            var post = await db.FbPosts.AsNoTracking().FirstOrDefaultAsync(p => p.Id == c.PostId);
            var root = c.ParentFbId ?? c.FbId;
            var thread = await db.FbComments.AsNoTracking().Where(x => x.PostId == c.PostId && (x.FbId == root || x.ParentFbId == root)).OrderBy(x => x.CreatedTime).ThenBy(x => x.Id).ToListAsync();
            JsonNode? postOut = null;
            if (post is not null)
            {
                var all = db.FbComments.AsNoTracking().Where(x => x.PostId == post.Id && !x.IsPage);
                postOut = J.Node(new
                {
                    id = post.Id, fb_id = post.FbId, page_id = post.PageId, message = post.Message, picture = post.Picture, permalink = post.Permalink, media_type = post.MediaType,
                    created_time = post.CreatedTime, owner_id = post.OwnerId, owner_name = nm.Get(post.OwnerId),
                    comments = await all.CountAsync(), pending = await all.CountAsync(x => x.Status == "new"),
                });
            }
            JsonNode? cust = null;
            if (!c.IsPage && !string.IsNullOrEmpty(c.FromId))
            {
                var mine = db.FbComments.AsNoTracking().Where(x => !x.IsPage && x.FromId == c.FromId && x.Status != "removed");
                cust = J.Node(new
                {
                    from_id = c.FromId, name = c.FromName, total = await mine.CountAsync(), pending = await mine.CountAsync(x => x.Status == "new"),
                    handled = await mine.CountAsync(x => x.Status == "replied" || x.Status == "done"),
                    first_seen = await mine.MinAsync(x => (DateTime?)x.CreatedTime), last_seen = await mine.MaxAsync(x => (DateTime?)x.CreatedTime),
                    lead_id = c.LeadId,
                });
            }
            return Results.Json(new { comment_id = c.Id, post = postOut, thread = thread.Select(x => CommentDict(x, nm)), customer = cust }, J.Opts);
        });

        // các chuỗi bình luận liên quan để tư vấn: của khách này / mới nhất trong bài / nhiều tương tác nhất / cả bài
        fb.MapGet("/comments/{cid:int}/related", async (int cid, HttpContext ctx, AppDb db, string? mode, int? skip, int? take) =>
        {
            var user = await ctx.CurrentUser(db);
            var c = await Target(cid, user, db);
            mode = mode is "customer" or "latest" or "top" or "post" ? mode : "customer";
            var (sk, tk) = (Math.Max(0, skip ?? 0), Math.Clamp(take ?? 8, 1, 30));
            var curRoot = c.ParentFbId ?? c.FbId;
            List<FbComment> all;
            if (mode == "customer")
            {
                if (c.IsPage || string.IsNullOrEmpty(c.FromId)) return Results.Json(new { mode, total = 0, more = false, items = Array.Empty<object>() }, J.Opts);
                var roots = await db.FbComments.AsNoTracking().Where(x => !x.IsPage && x.FromId == c.FromId && x.Status != "removed")
                    .OrderByDescending(x => x.CreatedTime).Take(300).Select(x => x.ParentFbId ?? x.FbId).Distinct().ToListAsync();
                roots.Remove(curRoot);
                all = roots.Count == 0 ? [] : await db.FbComments.AsNoTracking().Where(x => x.Status != "removed" && (roots.Contains(x.FbId) || (x.ParentFbId != null && roots.Contains(x.ParentFbId)))).OrderBy(x => x.CreatedTime).ThenBy(x => x.Id).Take(4000).ToListAsync();
            }
            else
                all = await db.FbComments.AsNoTracking().Where(x => x.PostId == c.PostId && x.Status != "removed" && x.FbId != curRoot && x.ParentFbId != curRoot).OrderBy(x => x.CreatedTime).ThenBy(x => x.Id).Take(4000).ToListAsync();
            var nm = await db.UserNames();
            var groups = all.GroupBy(x => x.ParentFbId ?? x.FbId).Select(g =>
            {
                var l = g.ToList();
                return new { Key = g.Key, Items = l, First = l[0].CreatedTime, Last = l[^1].CreatedTime, Replies = Math.Max(0, l.Count - 1), React = l.Sum(x => x.ReactionTotal),
                    Pending = l.Any(x => !x.IsPage && x.Status == "new"), Target = (l.LastOrDefault(x => !x.IsPage) ?? l[0]) };
            });
            var ordered = mode switch
            {
                "latest" => groups.OrderByDescending(g => g.Last),
                "top" => groups.OrderByDescending(g => g.React * 2 + g.Replies * 3).ThenByDescending(g => g.Last),
                "post" => groups.OrderBy(g => g.First),
                _ => groups.OrderByDescending(g => g.Last),
            };
            var list = ordered.ToList();
            if (mode == "top") list = list.Where(g => g.React + g.Replies > 0).ToList();
            var page = list.Skip(sk).Take(tk).ToList();
            var pids = page.Select(g => g.Target.PostId).Distinct().ToList();
            var posts = await db.FbPosts.AsNoTracking().Where(p => pids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Message);
            var items = page.Select(g => new
            {
                id = g.Target.Id, root = g.Key, post_id = g.Target.PostId, post = (posts.GetValueOrDefault(g.Target.PostId) ?? "").Trunc(90), first_time = g.First, last_time = g.Last,
                replies = g.Replies, reactions = g.React, pending = g.Pending, answered = !g.Pending && g.Items.Any(x => !x.IsPage), more = Math.Max(0, g.Items.Count - 10),
                messages = g.Items.TakeLast(10).Select(x => new
                {
                    x.Id, from_name = x.IsPage ? "Trang" : x.FromName, is_page = x.IsPage, mine = !x.IsPage && x.FromId == c.FromId, message = (x.Message ?? "").Trunc(400), x.CreatedTime,
                    by = nm.Get(x.RepliedBy), x.AttachmentType, x.Status, x.ReactionTotal, x.RepliedAt,
                }).ToList(),
            }).ToList();
            return Results.Json(new { mode, total = list.Count, more = sk + tk < list.Count, items }, J.Opts);
        });

        fb.MapPost("/comments/assign", async (BulkAssignIn data, HttpContext ctx, AppDb db) =>
        {
            var user = await ctx.CurrentUser(db);
            Lead(user);
            if (data.Ids is null || data.Ids.Count < 1) throw new ApiError(422, "ids: List should have at least 1 item after validation");
            if (data.Ids.Count > 500) throw new ApiError(422, "ids: List should have at most 500 items after validation");
            if (data.AssigneeId is int a && a != 0 && await db.Users.FindAsync(a) is null) throw ApiError.Bad("Nhân viên không tồn tại");
            var n = 0;
            foreach (var c in await db.FbComments.Where(c => data.Ids.Contains(c.Id) && !c.IsPage).ToListAsync())
            {
                c.AssigneeId = data.AssigneeId;
                n++;
            }
            await db.SaveChangesAsync();
            return new { assigned = n };
        });

        fb.MapPost("/comments/distribute", async (HttpContext ctx, AppDb db) =>
        {
            var user = await ctx.CurrentUser(db);
            Lead(user);
            var staff = await db.Users.Where(u => u.Active && u.AcceptChats && (u.Role == "sales" || u.Role == "leader")).OrderBy(u => u.Id).ToListAsync();
            if (staff.Count == 0) throw ApiError.Bad("Chưa có nhân viên nào đang nhận tương tác");
            var existing = await db.FbComments.Where(c => Open.Contains(c.Status) && c.AssigneeId != null).GroupBy(c => c.AssigneeId!.Value)
                .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            var load = staff.Select(u => (u.Id, N: existing.GetValueOrDefault(u.Id))).ToList();
            var n = 0;
            foreach (var c in await db.FbComments.Where(c => c.AssigneeId == null && !c.IsPage && Open.Contains(c.Status)).OrderBy(c => c.CreatedTime).ToListAsync())
            {
                var idx = 0;
                for (var i = 1; i < load.Count; i++) if (load[i].N < load[idx].N) idx = i;
                c.AssigneeId = load[idx].Id;
                load[idx] = (load[idx].Id, load[idx].N + 1);
                n++;
            }
            await db.SaveChangesAsync();
            return new { assigned = n };
        });

        fb.MapPatch("/comments/{cid:int}", async (int cid, JsonObject data, HttpContext ctx, AppDb db) =>
        {
            var user = await ctx.CurrentUser(db);
            var c = await db.FbComments.FindAsync(cid) ?? throw ApiError.NotFound("Not Found");
            if (data.Has("assignee_id"))
            {
                Lead(user);
                c.AssigneeId = ConversationApi.Truthy(data["assignee_id"]) ? int.Parse(data["assignee_id"]!.ToString(), CultureInfo.InvariantCulture) : null;
            }
            if (data.Has("status"))
            {
                await CanHandle(c, user, db);
                var st = data.Str("status");
                if (st is not ("new" or "done")) throw ApiError.Bad("Trạng thái không hợp lệ");
                if (st == "done" && c.Status != "done" && c.RepliedBy is null) { c.RepliedBy = user.Id; c.RepliedAt = Clock.Now; } // ghi nhận ai đã xử lý
                c.Status = st;
            }
            await db.SaveChangesAsync();
            return CommentDict(c, await db.UserNames());
        });

        fb.MapPost("/comments/{cid:int}/reply", async (int cid, ReplyIn data, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var user = await ctx.CurrentUser(db);
            var text = data.Text?.Trim() ?? "";
            if (text.Length > 8000) throw new ApiError(422, "text: Tối đa 8000 ký tự");
            var c = await Target(cid, user, db);
            await core.UsePageOfPost(c.PostId);
            string? attUrl = null, attType = null, shown = null;
            try
            {
                if (!string.IsNullOrEmpty(data.Sticker))
                {
                    if (!StickerName.IsMatch(data.Sticker)) throw ApiError.Bad("Sticker không hợp lệ");
                    var b = FileStore.PublicBase;
                    if (b == "") throw ApiError.Bad("Chưa cấu hình PUBLIC_URL nên Facebook không tải được sticker");
                    attUrl = $"{b}/stickers/{data.Sticker}.png"; attType = "sticker"; shown = $"/stickers/{data.Sticker}.png";
                }
                else if (data.UploadId is int uid)
                {
                    var up = await db.Uploads.FindAsync(uid) ?? throw ApiError.NotFound("Không tìm thấy tệp đã tải lên");
                    var url = FileStore.Url(up);
                    if (up.Kind == "image") { attUrl = url; attType = up.Mime == "image/gif" ? "animated_image" : "photo"; shown = FileStore.RelUrl(up); }
                    else if (up.Kind == "video")
                    {
                        // Graph API không cho Trang đính kèm video vào bình luận → gửi liên kết xem video (Facebook hiện thẻ xem trước)
                        text = (text + "\n" + url).Trim(); attType = "video"; shown = FileStore.RelUrl(up);
                    }
                    else throw ApiError.Bad("Bình luận Facebook chỉ đính kèm được ảnh, ảnh động GIF hoặc video");
                }
            }
            catch (FileError e) { throw ApiError.Bad(e.Message); }
            if (text == "" && attUrl is null) throw new ApiError(422, "text: Nhập nội dung hoặc chọn ảnh / sticker");
            var body = new Dictionary<string, object?>();
            if (text != "") body["message"] = text;
            if (attUrl is not null) body["attachment_url"] = attUrl;
            JsonObject res;
            try { res = await core.Graph(HttpMethod.Post, $"{c.FbId}/comments", json: body); }
            catch (ChannelError e) { throw ApiError.Bad(e.Message); }
            var r = core.AddPageReply(c, res.Str("id"), text, user, await core.PageId(), shown, attType);
            if (c.LeadId is int lid) db.Activities.Add(new Activity { Kind = "note", RelatedType = "lead", RelatedId = lid, UserId = user.Id, Content = $"Trả lời bình luận Facebook: {text.Trunc(200)}", CreatedAt = Clock.Now });
            await db.SaveChangesAsync();
            core.Poke.Send("fb");
            return new { ok = true, reply = CommentDict(r, await db.UserNames()) };
        });

        // Trang thích / bỏ thích bình luận
        fb.MapPost("/comments/{cid:int}/like", async (int cid, JsonObject data, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var user = await ctx.CurrentUser(db);
            var c = await db.FbComments.FindAsync(cid) ?? throw ApiError.NotFound("Không tìm thấy bình luận");
            if (!c.IsPage) await CanHandle(c, user, db);
            try { await core.SetPageLike(c, data.Truthy("like")); }
            catch (ChannelError e) { throw ApiError.Bad(e.Message); }
            return CommentDict(c, await db.UserNames());
        });

        // đồng bộ tăng dần — màn Bình luận Facebook gọi mỗi 10 giây khi đang mở (máy chủ tự giãn cách ≥ 8 giây cho mọi người dùng)
        fb.MapPost("/poll", async (HttpContext ctx, AppDb db, OmniCore core) =>
        {
            await ctx.CurrentUser(db);
            var r = await core.PollFacebook(TimeSpan.FromSeconds(8));
            return Results.Json(r is null ? new Dictionary<string, object?> { ["skipped"] = true } : r, J.Opts);
        });

        // link phát video của bài đăng video / reels
        fb.MapGet("/posts/{pid:int}/video", async (int pid, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            await ctx.CurrentUser(db);
            var post = await db.FbPosts.FindAsync(pid) ?? throw ApiError.NotFound("Không tìm thấy bài viết");
            try
            {
                var (src, pic) = await core.PostVideo(post);
                if (src is null) throw ApiError.Bad("Bài viết không có video hoặc Facebook không trả link phát");
                return Results.Json(new { source = src, picture = pic }, J.Opts);
            }
            catch (ChannelError e) { throw ApiError.Bad(e.Message); }
        });

        // lấy lại số cảm xúc các bình luận của bài (gọi khi mở bài; bỏ qua nếu vừa lấy trong 45 giây)
        fb.MapPost("/posts/{pid:int}/reactions", async (int pid, HttpContext ctx, AppDb db, OmniCore core, int? force) =>
        {
            await ctx.CurrentUser(db);
            var cut = Clock.Now - TimeSpan.FromSeconds(25);
            var cs = await db.FbComments.Where(x => x.PostId == pid && !x.FbId.StartsWith("local-") && x.Status != "removed").ToListAsync();
            if (force != 1 && cs.All(x => x.ReactionsAt > cut)) return Results.Json(new { changed = 0, skipped = true }, J.Opts);
            try { return Results.Json(new { changed = await core.RefreshReactions(cs) }, J.Opts); }
            catch (ChannelError e) { return Results.Json(new { changed = 0, error = e.Message }, J.Opts); }
        });

        fb.MapPost("/comments/{cid:int}/private-reply", async (int cid, ReplyIn data, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var user = await ctx.CurrentUser(db);
            V.Req(data.Text, "text", 1, 8000);
            var c = await Target(cid, user, db);
            await core.UsePageOfPost(c.PostId);
            JsonObject res;
            try { res = await core.Graph(HttpMethod.Post, "me/messages", json: new { recipient = new { comment_id = c.FbId }, message = new { text = data.Text } }); }
            catch (ChannelError e) { throw ApiError.Bad(e.Message); }
            int? convId = null;
            if (res.Str("recipient_id") is { Length: > 0 } psid)
            {
                var existed = await db.Conversations.AnyAsync(x => x.Channel == "messenger" && x.ExternalUserId == psid);
                var pm = await core.Ingest("messenger", psid, data.Text, [], res.Str("message_id"), null, direction: "out", pageId: await core.PageId());
                if (pm is not null) pm.SenderUserId = user.Id; // tính vào số tin nhân viên đã gửi trong giám sát / tổng quan
                var conv = await db.Conversations.FirstOrDefaultAsync(x => x.Channel == "messenger" && x.ExternalUserId == psid);
                if (conv is not null)
                {
                    if (!existed || conv.OwnerId is null) conv.OwnerId = c.AssigneeId ?? user.Id; // ai xử lý bình luận thì giữ luôn hội thoại
                    if (!string.IsNullOrEmpty(c.FromName) && conv.Name is { } nm && nm.StartsWith("Khách ")) conv.Name = c.FromName;
                    if (c.LeadId is not null && conv.LeadId is null) conv.LeadId = c.LeadId;
                    convId = conv.Id;
                }
            }
            if (c.Status == "new") { c.Status = "replied"; c.RepliedBy = user.Id; c.RepliedAt = Clock.Now; }
            if (c.LeadId is int plid) db.Activities.Add(new Activity { Kind = "note", RelatedType = "lead", RelatedId = plid, UserId = user.Id, Content = $"Nhắn riêng Messenger từ bình luận Facebook: {data.Text.Trunc(200)}", CreatedAt = Clock.Now });
            await db.SaveChangesAsync();
            core.Poke.Send("fb");
            return new { ok = true, conversation_id = convId };
        });

        fb.MapPost("/comments/{cid:int}/hide", async (int cid, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var user = await ctx.CurrentUser(db);
            var hidden = ctx.Request.Query["hidden"].ToString().ToLowerInvariant() is not ("0" or "false" or "f" or "no" or "n" or "off");
            var c = await Target(cid, user, db);
            await core.UsePageOfPost(c.PostId);
            try { await core.Graph(HttpMethod.Post, c.FbId, new() { ["is_hidden"] = hidden ? "true" : "false" }); }
            catch (ChannelError e) { throw ApiError.Bad(e.Message); }
            c.Status = hidden ? "hidden" : "new";
            await db.SaveChangesAsync();
            return new { ok = true };
        });

        fb.MapPost("/comments/{cid:int}/lead", async (int cid, HttpContext ctx, AppDb db) =>
        {
            var user = await ctx.CurrentUser(db);
            var c = await Target(cid, user, db);
            if (c.LeadId is int existing) return new { lead_id = existing };
            var lead = new Omini.Shared.Data.Lead { Name = c.FromName.NullIfEmpty() ?? "Khách bình luận", Source = "Facebook", Need = c.Message, OwnerId = c.AssigneeId ?? user.Id, CreatedAt = Clock.Now };
            db.Leads.Add(lead);
            await db.SaveChangesAsync();
            c.LeadId = lead.Id;
            db.Activities.Add(new Activity { Kind = "system", RelatedType = "lead", RelatedId = lead.Id, UserId = user.Id, Content = $"Tạo từ bình luận Facebook: {(c.Message ?? "").Trunc(300)}", CreatedAt = Clock.Now });
            await db.SaveChangesAsync();
            return new { lead_id = lead.Id };
        });

        fb.MapPost("/comments/{cid:int}/suggest", async (int cid, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var user = await ctx.CurrentUser(db);
            var c = await Target(cid, user, db);
            var post = await db.FbPosts.FindAsync(c.PostId);
            var root = c.ParentFbId ?? c.FbId;
            var thread = await db.FbComments.AsNoTracking().Where(x => x.FbId == root || x.ParentFbId == root).OrderBy(x => x.CreatedTime).ToListAsync();
            var context = new
            {
                bai_viet = (post?.Message ?? "").Trunc(1500),
                chuoi_binh_luan = thread.Select(x => new { tu = x.IsPage ? "trang" : x.FromName.NullIfEmpty() ?? "khach", noi_dung = x.Message }).ToList(),
                can_tra_loi = c.Message,
            };
            try { return new { text = await core.Ai.SuggestCommentReply(context) }; }
            catch (Omini.Shared.Ai.AiError e) { throw ApiError.Bad(e.Message); }
        });

        fb.MapPost("/sync", async (HttpContext ctx, AppDb db, OmniCore core) =>
        {
            Lead(await ctx.CurrentUser(db));
            try
            {
                var page = ctx.Request.Query["page"].ToString();
                var list = string.IsNullOrEmpty(page) || page == "all" ? (await core.Pages(true)).Select(x => x.PageId).ToList() : [page];
                if (list.Count == 0) throw ApiError.Bad("Chưa kết nối Page Facebook nào");
                var tot = new Dictionary<string, object?> { ["posts"] = 0, ["comments"] = 0 };
                var names = new List<string>();
                foreach (var pid in list)
                {
                    await core.UsePage(pid);
                    var r = await core.SyncFacebook();
                    tot["posts"] = (int)tot["posts"]! + (int)r["posts"]!; tot["comments"] = (int)tot["comments"]! + (int)r["comments"]!;
                    names.Add(r["page"]?.ToString() ?? pid);
                }
                tot["page"] = string.Join(", ", names);
                return Results.Json(tot, J.Opts);
            }
            catch (ChannelError e) { throw ApiError.Bad(e.Message); }
        });
    }
}
