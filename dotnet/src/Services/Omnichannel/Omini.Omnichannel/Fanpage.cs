using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Omini.Conversations;
using Omini.Shared.Ai;
using Omini.Shared.Data;
using Omini.Shared.Domain;
using Omini.Shared.Logging;
using Omini.Shared.Web;

namespace Omini.Omnichannel;

/// <summary>/api/fanpage/* — quản lý Fanpage: bài soạn & lịch đăng, duyệt bài, mẫu bài viết, cài đặt, tổng quan, gợi ý AI.</summary>
public static class FanpageApi
{
    static readonly string[] Statuses = ["draft", "pending", "scheduled", "publishing", "published", "failed", "rejected"];
    static readonly string[] Kinds = ["photo", "video", "link", "text"];

    static DateTime? ParseLocal(string? s) =>
        DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? DateTime.SpecifyKind(d, DateTimeKind.Unspecified) - Clock.Vn : null;

    static async Task<JsonObject> Out(AppDb db, FbPagePost p, Dictionary<int, string> names)
    {
        var d = J.Obj(p);
        var ids = OmniCore.MediaIds(p.Media);
        var ups = ids.Count == 0 ? [] : await db.Uploads.AsNoTracking().Where(u => ids.Contains(u.Id)).ToListAsync();
        d["media"] = new JsonArray(ids.Select(i => ups.FirstOrDefault(u => u.Id == i)).Where(u => u is not null)
            .Select(u => (JsonNode)J.Node(new { id = u!.Id, name = u.Name, kind = u.Kind, mime = u.Mime, size = u.Size, url = FileStoreUrl(u) })!).ToArray());
        d["created_by_name"] = names.Get(p.CreatedBy); d["approved_by_name"] = names.Get(p.ApprovedBy); d["assignee_name"] = names.Get(p.AssigneeId);
        d["permalink"] = p.FbPostId is null ? null : $"https://www.facebook.com/{p.FbPostId}";
        if (p.CampaignId is int cid) d["campaign_name"] = await db.FbPageCampaigns.AsNoTracking().Where(x => x.Id == cid).Select(x => x.Name).FirstOrDefaultAsync();
        if (p.FbPostId is not null && await db.FbPosts.AsNoTracking().Where(x => x.FbId == p.FbPostId).Select(x => new { x.Id, comments = db.FbComments.Count(c => c.PostId == x.Id && !c.IsPage), pending = db.FbComments.Count(c => c.PostId == x.Id && !c.IsPage && c.Status == "new") }).FirstOrDefaultAsync() is { } fp)
        { d["post_id"] = fp.Id; d["comments"] = fp.comments; d["pending_comments"] = fp.pending; }
        return d;
    }
    static string FileStoreUrl(Upload u) => Omini.Shared.Files.FileStore.RelUrl(u);

    static void Apply(FbPagePost p, JsonObject b, User u)
    {
        if (b.Has("kind")) p.Kind = V.OneOf(b.Str("kind"), "kind", Kinds);
        if (b.Has("message")) p.Message = b.Str("message")?.Trim().Trunc(63000).NullIfEmpty();
        if (b.Has("link")) p.Link = b.Str("link")?.Trim().Trunc(1000).NullIfEmpty();
        if (b.Has("first_comment")) p.FirstComment = b.Str("first_comment")?.Trim().Trunc(2000).NullIfEmpty();
        if (b.Has("assignee_id")) p.AssigneeId = b.Int("assignee_id");
        if (b.Has("campaign_id")) p.CampaignId = b.Int("campaign_id");
        if (b.Has("page_id")) p.PageId = b.Str("page_id")?.Trim().Trunc(40).NullIfEmpty();
        if (b.Has("theme")) p.Theme = b.Str("theme")?.Trim().Trunc(100).NullIfEmpty();
        if (b.Has("media"))
        {
            var ids = (b["media"] as JsonArray ?? []).Select(n => int.TryParse(n?.ToString(), out var i) ? i : 0).Where(i => i > 0).Distinct().Take(10).ToList();
            p.Media = ids.Count > 0 ? J.Dumps(ids) : null;
        }
        if (b.Has("scheduled_at"))
        {
            var s = b.Str("scheduled_at");
            p.ScheduledAt = string.IsNullOrWhiteSpace(s) ? null : ParseLocal(s) ?? throw new ApiError(422, "scheduled_at: Thời gian không hợp lệ");
        }
        p.UpdatedAt = Clock.Now;
    }

    /// <summary>Kiểm tra bài trước khi đăng / hẹn / gửi duyệt.</summary>
    static void Validate(FbPagePost p, bool forSchedule)
    {
        var media = OmniCore.MediaIds(p.Media);
        switch (p.Kind)
        {
            case "photo" when media.Count == 0 && string.IsNullOrWhiteSpace(p.Message): throw ApiError.Bad("Nhập nội dung hoặc chọn ảnh");
            case "video" when media.Count == 0: throw ApiError.Bad("Chưa chọn video");
            case "link" when string.IsNullOrWhiteSpace(p.Link) || !Uri.TryCreate(p.Link, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"):
                throw ApiError.Bad("Liên kết không hợp lệ (cần bắt đầu bằng http:// hoặc https://)");
            case "text" when string.IsNullOrWhiteSpace(p.Message): throw ApiError.Bad("Bài viết chưa có nội dung");
        }
        if (forSchedule)
        {
            if (p.ScheduledAt is null) throw ApiError.Bad("Chọn thời gian hẹn đăng");
            var diff = p.ScheduledAt.Value - Clock.Now;
            if (diff < TimeSpan.FromMinutes(1)) throw ApiError.Bad("Thời gian hẹn đã qua — chọn giờ trong tương lai");
            if (diff > TimeSpan.FromDays(75)) throw ApiError.Bad("Chỉ hẹn được tối đa 75 ngày tới");
        }
    }

    static async Task<FbPagePost> Get(AppDb db, int id) => await db.FbPagePosts.FirstOrDefaultAsync(x => x.Id == id) ?? throw ApiError.NotFound("Không tìm thấy bài viết");

    static void CanEdit(FbPagePost p, User u)
    {
        if (p.Status is "publishing" or "published") throw ApiError.Bad("Bài đã đăng / đang đăng — không sửa được");
        if (!u.SeesAll() && p.CreatedBy != u.Id) throw ApiError.Forbidden("Chỉ người soạn hoặc quản lý được sửa bài này");
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/fanpage");

        // ============================================================ bài soạn & lịch đăng
        g.MapGet("/posts", async (HttpContext ctx, AppDb db, string? status, string? month, string? page) =>
        {
            var u = await ctx.CurrentUser(db);
            var q = db.FbPagePosts.AsNoTracking().AsQueryable();
            if (!u.SeesAll()) q = q.Where(x => x.CreatedBy == u.Id);
            if (!string.IsNullOrEmpty(page) && page != "all") q = q.Where(x => x.PageId == page);
            var counts = await q.GroupBy(x => x.Status).Select(x => new { x.Key, N = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            if (!string.IsNullOrEmpty(status) && Statuses.Contains(status)) q = q.Where(x => x.Status == status);
            if (DateOnly.TryParse(month + "-01", CultureInfo.InvariantCulture, out var m))
            {
                var from = m.ToDateTime(TimeOnly.MinValue) - Clock.Vn; var to = m.AddMonths(1).ToDateTime(TimeOnly.MinValue) - Clock.Vn;
                q = q.Where(x => (x.ScheduledAt ?? x.PublishedAt ?? x.CreatedAt) >= from && (x.ScheduledAt ?? x.PublishedAt ?? x.CreatedAt) < to);
            }
            var items = await q.OrderByDescending(x => x.Status == "pending").ThenByDescending(x => x.ScheduledAt ?? x.PublishedAt ?? x.UpdatedAt).Take(300).ToListAsync();
            var names = await db.UserNames();
            var arr = new JsonArray();
            foreach (var p in items) arr.Add(await Out(db, p, names));
            return Results.Json(new { items = arr, counts }, J.Opts);
        });

        g.MapGet("/posts/{id:int}", async (int id, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            var p = await Get(db, id);
            if (!u.SeesAll() && p.CreatedBy != u.Id) throw ApiError.Forbidden();
            return Results.Json(await Out(db, p, await db.UserNames()), J.Opts);
        });

        // tạo / lưu nháp
        g.MapPost("/posts", async (JsonObject b, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var u = await ctx.CurrentUser(db);
            var p = new FbPagePost { CreatedBy = u.Id, CreatedAt = Clock.Now };
            Apply(p, b, u);
            p.PageId ??= await core.PageId(); // không chọn Page → Page mặc định
            db.FbPagePosts.Add(p);
            await db.SaveChangesAsync();
            return Results.Json(await Out(db, p, await db.UserNames()), J.Opts);
        });

        g.MapPut("/posts/{id:int}", async (int id, JsonObject b, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            var p = await Get(db, id);
            CanEdit(p, u);
            Apply(p, b, u);
            if (p.Status is "failed" or "rejected") p.Status = "draft";
            await db.SaveChangesAsync();
            return Results.Json(await Out(db, p, await db.UserNames()), J.Opts);
        });

        g.MapDelete("/posts/{id:int}", async (int id, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            var p = await Get(db, id);
            if (p.Status is "publishing") throw ApiError.Bad("Bài đang được đăng");
            if (p.Status == "published") throw ApiError.Bad("Bài đã đăng lên Facebook — xóa trực tiếp trên Facebook (CRM không xóa bài đã đăng)");
            if (!u.SeesAll() && p.CreatedBy != u.Id) throw ApiError.Forbidden();
            db.FbPagePosts.Remove(p);
            await db.SaveChangesAsync();
            return Results.Json(new { ok = true }, J.Opts);
        });

        // gửi đi: mode = now | schedule | review
        g.MapPost("/posts/{id:int}/submit", async (int id, JsonObject b, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var u = await ctx.CurrentUser(db);
            var p = await Get(db, id);
            CanEdit(p, u);
            Apply(p, b, u);
            var mode = b.Str("mode") ?? "now";
            Validate(p, mode == "schedule");
            await SubmitOne(p, mode, u, db, core);
            return Results.Json(await Out(db, p, await db.UserNames()), J.Opts);
        });

        // đăng MỘT nội dung lên NHIỀU Page: mỗi Page một bài riêng (cùng group_id) để trạng thái, giờ đăng, lỗi, bình luận của từng Page độc lập
        g.MapPost("/posts/multi", async (JsonObject b, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var u = await ctx.CurrentUser(db);
            var ids = (b["page_ids"] as JsonArray ?? []).Select(x => x?.ToString()?.Trim()).Where(x => !string.IsNullOrEmpty(x)).Distinct().ToList()!;
            if (ids.Count == 0) throw ApiError.Bad("Chưa chọn Page nào");
            if (ids.Count > 10) throw ApiError.Bad("Tối đa 10 Page mỗi lần đăng");
            var mode = b.Str("mode") ?? "now";
            if (mode is not ("now" or "schedule" or "review")) throw ApiError.Bad("Chế độ đăng không hợp lệ");
            var pages = await db.FbPages.AsNoTracking().Where(x => ids.Contains(x.PageId)).ToListAsync();
            foreach (var pid in ids)
            {
                var pg = pages.FirstOrDefault(x => x.PageId == pid) ?? throw ApiError.Bad($"Page {pid} chưa được kết nối");
                if (!pg.Active || pg.Token is null) throw ApiError.Bad($"Page \"{pg.Name}\" đang tắt hoặc chưa có mã truy cập");
            }
            var group = Guid.NewGuid().ToString("N");
            var posts = new List<FbPagePost>();
            await using (var tx = await db.Database.BeginTransactionAsync())
            {
                for (var i = 0; i < ids.Count; i++)
                {
                    FbPagePost p;
                    if (i == 0 && b.Int("id") is int eid) { p = await Get(db, eid); CanEdit(p, u); }   // bản nháp đang soạn trở thành bài của Page đầu tiên
                    else { p = new FbPagePost { CreatedBy = u.Id, CreatedAt = Clock.Now }; db.FbPagePosts.Add(p); }
                    Apply(p, b, u);
                    p.PageId = ids[i]; p.GroupId = group; p.CampaignId = null;
                    if (i == 0 && p.Id != 0 && p.Status is "published" or "publishing") throw ApiError.Bad("Bài này đã đăng, không đăng lại được");
                    Validate(p, mode == "schedule");
                    posts.Add(p);
                }
                await db.SaveChangesAsync();
                await tx.CommitAsync();
            }
            var results = new List<object>();
            foreach (var p in posts)
            {
                string? err = null;
                try { await SubmitOne(p, mode, u, db, core); }
                catch (ApiError e) { err = e.Detail; }
                catch (Exception e) { err = e.Message; }
                if (p.Status == "failed") err ??= p.Error;
                results.Add(new { id = p.Id, page_id = p.PageId, page_name = pages.First(x => x.PageId == p.PageId).Name, status = p.Status, error = err, fb_post_id = p.FbPostId, scheduled_at = p.ScheduledAt });
            }
            OpsLog.Agent("fanpage.submit_multi", u, kv: new { group, pages = ids.Count, mode });
            return Results.Json(new { group_id = group, results }, J.Opts);
        });

        // duyệt / từ chối (quản lý)
        g.MapPost("/posts/{id:int}/approve", async (int id, JsonObject b, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var u = await ctx.CurrentUser(db);
            u.RequireLead("Chỉ quản lý hoặc trưởng nhóm được duyệt bài");
            var p = await Get(db, id);
            if (p.Status != "pending") throw ApiError.Bad("Bài không ở trạng thái chờ duyệt");
            p.ApprovedBy = u.Id; p.ApprovedAt = Clock.Now; p.RejectReason = null;
            if (p.ScheduledAt is { } t && t > Clock.Now + TimeSpan.FromMinutes(1)) p.Status = "scheduled";
            else { p.ScheduledAt = null; p.Status = "publishing"; }
            await db.SaveChangesAsync();
            if (p.Status == "publishing") await core.PublishPagePost(p);
            OpsLog.Agent("fanpage.approve", u, kv: new { post = p.Id, status = p.Status });
            core.Poke.Send("fb");
            return Results.Json(await Out(db, p, await db.UserNames()), J.Opts);
        });

        g.MapPost("/posts/{id:int}/reject", async (int id, JsonObject b, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var u = await ctx.CurrentUser(db);
            u.RequireLead("Chỉ quản lý hoặc trưởng nhóm được từ chối bài");
            var p = await Get(db, id);
            if (p.Status != "pending") throw ApiError.Bad("Bài không ở trạng thái chờ duyệt");
            p.Status = "rejected"; p.RejectReason = b.Str("reason")?.Trim().Trunc(500).NullIfEmpty() ?? "Chưa đạt yêu cầu"; p.UpdatedAt = Clock.Now;
            await db.SaveChangesAsync();
            core.Poke.Send("fb");
            return Results.Json(await Out(db, p, await db.UserNames()), J.Opts);
        });

        // hủy hẹn giờ → về nháp
        g.MapPost("/posts/{id:int}/unschedule", async (int id, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var u = await ctx.CurrentUser(db);
            var p = await Get(db, id);
            if (!u.SeesAll() && p.CreatedBy != u.Id) throw ApiError.Forbidden();
            if (p.Status is not ("scheduled" or "pending")) throw ApiError.Bad("Bài không đang hẹn giờ");
            p.Status = "draft"; p.UpdatedAt = Clock.Now;
            await db.SaveChangesAsync();
            core.Poke.Send("fb");
            return Results.Json(await Out(db, p, await db.UserNames()), J.Opts);
        });

        // đổi ngày giờ hẹn (kéo thả trên lịch)
        g.MapPost("/posts/{id:int}/reschedule", async (int id, JsonObject b, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var u = await ctx.CurrentUser(db);
            var p = await Get(db, id);
            if (!u.SeesAll() && p.CreatedBy != u.Id) throw ApiError.Forbidden();
            if (p.Status is not ("scheduled" or "pending" or "draft")) throw ApiError.Bad("Bài này không đổi giờ được");
            p.ScheduledAt = ParseLocal(b.Str("scheduled_at")) ?? throw new ApiError(422, "scheduled_at: Thời gian không hợp lệ");
            if (p.Status == "scheduled") Validate(p, true);
            p.UpdatedAt = Clock.Now;
            await db.SaveChangesAsync();
            core.Poke.Send("fb");
            return Results.Json(await Out(db, p, await db.UserNames()), J.Opts);
        });

        MapCampaigns(g);

        // ============================================================ mẫu bài viết
        g.MapGet("/templates", async (HttpContext ctx, AppDb db) =>
        {
            await ctx.CurrentUser(db);
            var items = await db.FbPostTemplates.AsNoTracking().OrderBy(x => x.Category).ThenBy(x => x.Name).ToListAsync();
            return Results.Json(items, J.Opts);
        });

        g.MapPost("/templates", async (JsonObject b, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            var t = new FbPostTemplate { CreatedBy = u.Id };
            ApplyTpl(t, b);
            db.FbPostTemplates.Add(t);
            await db.SaveChangesAsync();
            return Results.Json(t, J.Opts);
        });

        g.MapPut("/templates/{id:int}", async (int id, JsonObject b, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            var t = await db.FbPostTemplates.FindAsync(id) ?? throw ApiError.NotFound();
            if (!u.SeesAll() && t.CreatedBy != u.Id) throw ApiError.Forbidden();
            ApplyTpl(t, b);
            await db.SaveChangesAsync();
            return Results.Json(t, J.Opts);
        });

        g.MapDelete("/templates/{id:int}", async (int id, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            var t = await db.FbPostTemplates.FindAsync(id) ?? throw ApiError.NotFound();
            if (!u.SeesAll() && t.CreatedBy != u.Id) throw ApiError.Forbidden();
            db.FbPostTemplates.Remove(t);
            await db.SaveChangesAsync();
            return Results.Json(new { ok = true }, J.Opts);
        });

        // ============================================================ cài đặt Fanpage
        g.MapGet("/settings", async (HttpContext ctx, AppDb db, OmniCore core, string? page) =>
        {
            await ctx.CurrentUser(db);
            var c = await core.Settings(true);
            var pages = await core.Pages();
            var cur = await core.UsePage(page == "all" ? null : page);
            var (name, scopes, err) = cur is null ? (null, new List<string>(), (string?)null) : await core.FbScopes();
            var need = new[]
            {
                new { scope = "pages_manage_posts", label = "Đăng bài lên Trang", ok = scopes.Contains("pages_manage_posts") },
                new { scope = "pages_manage_engagement", label = "Trả lời / thích bình luận", ok = scopes.Contains("pages_manage_engagement") },
                new { scope = "pages_read_engagement", label = "Đọc bài viết & bình luận", ok = scopes.Contains("pages_read_engagement") },
                new { scope = "pages_read_user_content", label = "Đọc nội dung khách đăng", ok = scopes.Contains("pages_read_user_content") },
                new { scope = "read_insights", label = "Thống kê Trang (Tổng quan)", ok = scopes.Contains("read_insights") },
            };
            return Results.Json(new
            {
                connected = pages.Any(x => x.Active && x.Token != null), page_name = name ?? cur?.Name, page_id = cur?.PageId, error = err,
                pages = pages.Select(x => new { id = x.Id, page_id = x.PageId, name = x.Name, picture = x.Picture, category = x.Category, active = x.Active, is_default = x.IsDefault, check_error = x.CheckError, checked_at = x.CheckedAt, connected_at = x.CreatedAt }), permissions = need, public_url = Omini.Shared.Files.FileStore.PublicBase,
                default_assignee_id = int.TryParse(c.Get("fbp_default_assignee"), out var a) ? a : (int?)null,
                default_first_comment = c.Get("fbp_first_comment"), require_approval = c.Get("fbp_require_approval") == "1",
                autoreply_on = c.Get("fbp_autoreply_on") == "1", autoreply_rules = OmniCore.AutoRules(c.Get("fbp_autoreply_rules")),
                golden_hours = c.Get("fbp_golden_hours") ?? "11:30,19:30,20:30",
            }, J.Opts);
        });

        g.MapPut("/settings", async (JsonObject b, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var u = await ctx.CurrentUser(db);
            u.RequireLead("Chỉ quản lý hoặc trưởng nhóm được đổi cài đặt Fanpage");
            if (b.Has("default_assignee_id")) await core.SetSetting("fbp_default_assignee", b.Int("default_assignee_id")?.ToString());
            if (b.Has("default_first_comment")) await core.SetSetting("fbp_first_comment", b.Str("default_first_comment")?.Trim().Trunc(2000).NullIfEmpty());
            if (b.Has("require_approval")) await core.SetSetting("fbp_require_approval", b.Truthy("require_approval") ? "1" : "0");
            if (b.Has("autoreply_on")) await core.SetSetting("fbp_autoreply_on", b.Truthy("autoreply_on") ? "1" : "0");
            if (b.Has("golden_hours")) await core.SetSetting("fbp_golden_hours", b.Str("golden_hours")?.Trim().Trunc(100).NullIfEmpty());
            if (b.Has("autoreply_rules"))
            {
                var rules = (b["autoreply_rules"] as JsonArray ?? []).OfType<JsonObject>()
                    .Select(r => new OmniCore.AutoRule((r.Str("keywords") ?? "").Trim().Trunc(300), (r.Str("reply") ?? "").Trim().Trunc(2000)))
                    .Where(r => r.Keywords.Length > 0 && r.Reply.Length > 0).Take(30).ToList();
                await core.SetSetting("fbp_autoreply_rules", rules.Count > 0 ? J.Dumps(rules) : null);
            }
            await db.SaveChangesAsync();
            OpsLog.Agent("fanpage.settings", u);
            return Results.Json(new { ok = true }, J.Opts);
        });

        // ============================================================ quản lý nhiều Page
        g.MapGet("/pages", async (HttpContext ctx, AppDb db, OmniCore core) =>
        {
            await ctx.CurrentUser(db);
            var list = await core.Pages();
            return Results.Json(list.Select(x => new { id = x.Id, page_id = x.PageId, name = x.Name, picture = x.Picture, category = x.Category, active = x.Active,
                is_default = x.IsDefault, connected = x.Token != null, check_error = x.CheckError, checked_at = x.CheckedAt }), J.Opts);
        });

        // dán mã (người dùng dài hạn hoặc mã Trang) → liệt kê các Page quản lý được để chọn; mã Trang được giữ phía máy chủ, không trả ra giao diện
        g.MapPost("/pages/discover", async (JsonObject b, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var u = await ctx.CurrentUser(db);
            u.RequireLead("Chỉ quản lý hoặc trưởng nhóm được kết nối Page Facebook");
            try
            {
                var found = await core.DiscoverPages(b.Str("token") ?? "");
                var ticket = Guid.NewGuid().ToString("N");
                Tickets[ticket] = (Clock.Now, u.Id, found);
                foreach (var k in Tickets.Where(x => Clock.Now - x.Value.At > TimeSpan.FromMinutes(15)).Select(x => x.Key).ToList()) Tickets.TryRemove(k, out _);
                var have = (await core.Pages()).Select(x => x.PageId).ToHashSet();
                return Results.Json(new { ticket, pages = found.Select(x => new { page_id = x.PageId, name = x.Name, category = x.Category, picture = x.Picture, added = have.Contains(x.PageId) }) }, J.Opts);
            }
            catch (ChannelError e) { throw ApiError.Bad(e.Message); }
        });

        g.MapPost("/pages/add", async (JsonObject b, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var u = await ctx.CurrentUser(db);
            u.RequireLead("Chỉ quản lý hoặc trưởng nhóm được kết nối Page Facebook");
            if (!Tickets.TryGetValue(b.Str("ticket") ?? "", out var t) || t.User != u.Id) throw ApiError.Bad("Phiên chọn Page đã hết hạn — hãy dán lại mã");
            var want = (b["page_ids"] as JsonArray ?? []).Select(x => x?.ToString()).Where(x => !string.IsNullOrEmpty(x)).ToHashSet();
            var pick = t.Pages.Where(x => want.Contains(x.PageId)).ToList();
            if (pick.Count == 0) throw ApiError.Bad("Chưa chọn Page nào");
            var saved = await core.SavePages(pick, u.Id);
            Tickets.TryRemove(b.Str("ticket")!, out _);
            OpsLog.Agent("fanpage.pages.add", u, kv: new { pages = saved.Select(x => x.Name).ToArray() });
            return Results.Json(new { ok = true, added = saved.Count }, J.Opts);
        });

        g.MapPut("/pages/{id:int}", async (int id, JsonObject b, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            u.RequireLead("Chỉ quản lý hoặc trưởng nhóm được sửa Page Facebook");
            var p = await db.FbPages.FindAsync(id) ?? throw ApiError.NotFound("Không tìm thấy Page");
            if (b.Has("active")) { p.Active = b.Truthy("active"); if (!p.Active && p.IsDefault) p.IsDefault = false; }
            if (b.Has("is_default") && b.Truthy("is_default"))
            {
                if (!p.Active) throw ApiError.Bad("Bật Page trước khi đặt làm mặc định");
                await db.FbPages.Where(x => x.IsDefault).ExecuteUpdateAsync(x => x.SetProperty(y => y.IsDefault, false));
                p.IsDefault = true;
            }
            await db.SaveChangesAsync();
            if (!await db.FbPages.AnyAsync(x => x.IsDefault) && await db.FbPages.Where(x => x.Active).OrderBy(x => x.Id).FirstOrDefaultAsync() is { } f) { f.IsDefault = true; await db.SaveChangesAsync(); }
            return Results.Json(new { ok = true }, J.Opts);
        });

        // gỡ Page: xóa mã truy cập, giữ lại bài viết / bình luận / hội thoại đã có
        g.MapDelete("/pages/{id:int}", async (int id, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var u = await ctx.CurrentUser(db);
            u.RequireLead("Chỉ quản lý hoặc trưởng nhóm được gỡ Page Facebook");
            var p = await db.FbPages.FindAsync(id) ?? throw ApiError.NotFound("Không tìm thấy Page");
            var wasDefault = p.IsDefault;
            var queued = await db.FbPagePosts.CountAsync(x => x.PageId == p.PageId && (x.Status == "scheduled" || x.Status == "pending"));
            if (queued > 0 && !ctx.Request.Query.ContainsKey("force")) throw ApiError.Bad($"Page còn {queued} bài đang hẹn giờ / chờ duyệt — hủy các bài đó trước, hoặc gỡ vẫn tiếp tục để các bài báo lỗi khi tới giờ");
            db.FbPages.Remove(p);
            if ((await core.Settings(true)).Get("fb_page_id") == p.PageId) { await core.SetSetting("fb_page_token", null); await core.SetSetting("fb_page_id", null); } // không để cấu hình cũ tự thêm lại
            await db.SaveChangesAsync();
            if (wasDefault && await db.FbPages.Where(x => x.Active).OrderBy(x => x.Id).FirstOrDefaultAsync() is { } f) { f.IsDefault = true; await db.SaveChangesAsync(); }
            OpsLog.Agent("fanpage.pages.remove", u, kv: new { page = p.Name });
            return Results.Json(new { ok = true }, J.Opts);
        });

        g.MapPost("/pages/check", async (HttpContext ctx, AppDb db, OmniCore core) =>
        {
            await ctx.CurrentUser(db);
            await core.CheckPages();
            return Results.Json(new { ok = true }, J.Opts);
        });

        // ============================================================ tổng quan
        g.MapGet("/overview", async (HttpContext ctx, AppDb db, OmniCore core, int? days, int? refresh, string? page) =>
        {
            await ctx.CurrentUser(db);
            try { return Results.Json(await core.FanpageOverview(days ?? 14, refresh == 1, page == "all" ? null : page), J.Opts); }
            catch (ChannelError e) { throw ApiError.Bad(e.Message); }
        });

        // đếm cho menu: bài chờ duyệt, bài lỗi
        g.MapGet("/badge", async (HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            var pending = u.SeesAll() ? await db.FbPagePosts.CountAsync(x => x.Status == "pending") : 0;
            var failed = await db.FbPagePosts.CountAsync(x => x.Status == "failed" && (u.SeesAll() || x.CreatedBy == u.Id));
            return Results.Json(new { pending, failed }, J.Opts);
        });

        // ============================================================ AI viết bài
        g.MapPost("/ai", async (JsonObject b, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            await ctx.CurrentUser(db);
            var mode = b.Str("mode") == "rewrite" ? "rewrite" : "write";
            var brief = b.Str("brief")?.Trim().Trunc(2000) ?? "";
            var draft = b.Str("message")?.Trim().Trunc(8000) ?? "";
            if (mode == "write" && brief.Length < 5 && draft.Length < 5) throw ApiError.Bad("Nhập ý chính (vd: khuyến mãi giảm 30% gói Pro đến hết 31/12) để AI viết bài");
            if (mode == "rewrite" && draft.Length < 5) throw ApiError.Bad("Chưa có nội dung để viết lại");
            var sys = "Bạn là chuyên viên nội dung mạng xã hội cho một doanh nghiệp Việt Nam. Viết bài đăng Fanpage Facebook bằng tiếng Việt: tiêu đề thu hút, câu ngắn, " +
                      "dùng emoji vừa phải, chia dòng dễ đọc, có lời kêu gọi hành động ở cuối và 3-5 hashtag. Không bịa số liệu, giá hay cam kết không có trong thông tin được cung cấp. Chỉ trả về nội dung bài viết.";
            var prompt = mode == "write" ? $"Viết bài đăng Fanpage từ ý chính sau:\n{brief}" + (draft.Length > 0 ? $"\n\nBản nháp tham khảo:\n{draft}" : "")
                : $"Viết lại bài đăng sau cho hấp dẫn hơn, giữ nguyên thông tin:\n{draft}" + (brief.Length > 0 ? $"\n\nYêu cầu thêm: {brief}" : "");
            try { return Results.Json(new { text = (await core.Ai.Ask(sys, prompt, 2000)).Trim() }, J.Opts); }
            catch (AiError e) { throw ApiError.Bad(e.Message); }
        });
    }

    static void ApplyTpl(FbPostTemplate t, JsonObject b)
    {
        if (b.Has("name")) t.Name = V.Req(b.Str("name")?.Trim(), "name", 1, 200);
        if (b.Has("category")) t.Category = b.Str("category")?.Trim().Trunc(60).NullIfEmpty();
        if (b.Has("message")) t.Message = V.Req(b.Str("message")?.Trim(), "message", 1, 20000);
    }

    /// <summary>Gửi duyệt / hẹn giờ / đăng ngay một bài đã hợp lệ (dùng chung cho một Page và nhiều Page).</summary>
    static async Task SubmitOne(FbPagePost p, string mode, User u, AppDb db, OmniCore core)
    {
        var needReview = (await core.Settings()).Get("fbp_require_approval") == "1" && !u.SeesAll();
        if (mode == "review" || needReview)
        {
            p.Status = "pending"; p.RejectReason = null;
            await db.SaveChangesAsync();
            core.Poke.Send("fb");
            return;
        }
        if (mode == "schedule") { p.Status = "scheduled"; p.ApprovedBy ??= u.Id; p.ApprovedAt ??= Clock.Now; }
        else { p.ScheduledAt = null; p.Status = "publishing"; p.ApprovedBy ??= u.Id; p.ApprovedAt ??= Clock.Now; }
        await db.SaveChangesAsync();
        if (mode != "schedule") await core.PublishPagePost(p);
        OpsLog.Agent("fanpage.submit", u, kv: new { post = p.Id, mode, status = p.Status });
        core.Poke.Send("fb");
    }

    // ------------------------------------------------------------------ chiến dịch đăng bài
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime At, int User, List<OmniCore.PageCandidate> Pages)> Tickets = new();
    static readonly string[] Goals = ["awareness", "sales", "engage", "recruit", "event"];
    static readonly System.Collections.Concurrent.ConcurrentDictionary<int, (DateTime At, JsonObject Data)> CampStats = new();

    static string? NormTag(string? t)
    {
        t = new string((t ?? "").Where(ch => char.IsLetterOrDigit(ch) || ch == '_').ToArray());
        return t.Length == 0 ? null : "#" + t.Trunc(50);
    }

    static async Task<JsonObject> CampOut(AppDb db, FbPageCampaign c, Dictionary<int, string> names)
    {
        var d = J.Obj(c);
        try { d["plan"] = string.IsNullOrEmpty(c.Plan) ? null : JsonNode.Parse(c.Plan); } catch { d["plan"] = null; }
        d["assignee_name"] = names.Get(c.AssigneeId); d["created_by_name"] = names.Get(c.CreatedBy);
        var posts = await db.FbPagePosts.AsNoTracking().Where(x => x.CampaignId == c.Id).Select(x => new { x.Status, x.Message, x.Media, x.Link, x.ScheduledAt, x.PublishedAt }).ToListAsync();
        int N(string st) => posts.Count(x => x.Status == st);
        var need = posts.Count(x => x.Status is "draft" or "rejected" && string.IsNullOrWhiteSpace(x.Message) && OmniCore.MediaIds(x.Media).Count == 0 && string.IsNullOrWhiteSpace(x.Link));
        var next = posts.Where(x => x.Status == "scheduled" && x.ScheduledAt > Clock.Now).OrderBy(x => x.ScheduledAt).FirstOrDefault();
        var effective = c.Status;
        if (c.Status == "running" && c.EndDate is { } ed && ed < Clock.VnToday && N("scheduled") + N("publishing") == 0) effective = "ended";
        d["status"] = effective;
        d["counts"] = J.Node(new { total = posts.Count, published = N("published"), scheduled = N("scheduled"), pending = N("pending"), draft = N("draft") + N("rejected"), failed = N("failed"), need_content = need });
        d["next_at"] = next?.ScheduledAt is { } t ? J.Iso(t) : null;
        return d;
    }

    static void ApplyCamp(FbPageCampaign c, JsonObject b)
    {
        if (b.Has("name")) c.Name = V.Req(b.Str("name")?.Trim(), "name", 1, 200);
        if (b.Has("goal")) c.Goal = V.OneOf(b.Str("goal"), "goal", Goals);
        if (b.Has("description")) c.Description = b.Str("description")?.Trim().Trunc(1000).NullIfEmpty();
        if (b.Has("start_date")) c.StartDate = DateOnly.TryParse(b.Str("start_date"), CultureInfo.InvariantCulture, out var s) ? s : null;
        if (b.Has("end_date")) c.EndDate = DateOnly.TryParse(b.Str("end_date"), CultureInfo.InvariantCulture, out var e) ? e : null;
        if (c.StartDate is { } s1 && c.EndDate is { } e1 && e1 < s1) throw new ApiError(422, "end_date: Ngày kết thúc trước ngày bắt đầu");
        if (b.Has("hashtag")) c.Hashtag = NormTag(b.Str("hashtag"));
        if (b.Has("assignee_id")) c.AssigneeId = b.Int("assignee_id");
        if (b.Has("first_comment")) c.FirstComment = b.Str("first_comment")?.Trim().Trunc(2000).NullIfEmpty();
        if (b.Has("page_id")) c.PageId = b.Str("page_id")?.Trim().Trunc(40).NullIfEmpty();
        if (b.Has("plan")) c.Plan = b["plan"] is JsonObject po ? po.ToJsonString().Trunc(4000) : null;
        c.UpdatedAt = Clock.Now;
    }

    static async Task<FbPageCampaign> GetCamp(AppDb db, int id) => await db.FbPageCampaigns.FirstOrDefaultAsync(x => x.Id == id) ?? throw ApiError.NotFound("Không tìm thấy chiến dịch");

    static void MapCampaigns(RouteGroupBuilder g)
    {
        g.MapGet("/campaigns", async (HttpContext ctx, AppDb db, string? page) =>
        {
            await ctx.CurrentUser(db);
            var cq = db.FbPageCampaigns.AsNoTracking().AsQueryable();
            if (!string.IsNullOrEmpty(page) && page != "all") cq = cq.Where(x => x.PageId == page);
            var list = await cq.OrderByDescending(x => x.Status == "running").ThenByDescending(x => x.Id).ToListAsync();
            var names = await db.UserNames();
            var arr = new JsonArray();
            foreach (var c in list) arr.Add(await CampOut(db, c, names));
            return Results.Json(arr, J.Opts);
        });

        g.MapGet("/campaigns/{id:int}", async (int id, HttpContext ctx, AppDb db) =>
        {
            await ctx.CurrentUser(db);
            var c = await GetCamp(db, id);
            var names = await db.UserNames();
            var d = await CampOut(db, c, names);
            var posts = await db.FbPagePosts.AsNoTracking().Where(x => x.CampaignId == id).OrderBy(x => x.ScheduledAt ?? x.PublishedAt ?? x.CreatedAt).ThenBy(x => x.Id).ToListAsync();
            var arr = new JsonArray();
            foreach (var p in posts) arr.Add(await Out(db, p, names));
            d["posts"] = arr;
            return Results.Json(d, J.Opts);
        });

        // dựng chiến dịch + các bài nháp đã xếp lịch (slots do giao diện sinh, người dùng chỉnh được)
        g.MapPost("/campaigns", async (JsonObject b, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var u = await ctx.CurrentUser(db);
            if (!b.Has("name")) throw new ApiError(422, "name: Nhập tên chiến dịch");
            var slots = (b["slots"] as JsonArray ?? []).OfType<JsonObject>().ToList();
            if (slots.Count > 100) throw ApiError.Bad("Tối đa 100 bài mỗi chiến dịch");
            var c = new FbPageCampaign { CreatedBy = u.Id, CreatedAt = Clock.Now };
            ApplyCamp(c, b);
            c.PageId ??= await core.PageId();
            await using var tx = await db.Database.BeginTransactionAsync();
            db.FbPageCampaigns.Add(c);
            await db.SaveChangesAsync();
            var kind = V.OneOf(b.Str("kind") ?? "photo", "kind", Kinds);
            foreach (var sl in slots)
            {
                var p = new FbPagePost { CreatedBy = u.Id, Kind = kind, CampaignId = c.Id, AssigneeId = c.AssigneeId, FirstComment = c.FirstComment };
                Apply(p, sl, u);
                p.CampaignId = c.Id; p.PageId = c.PageId; // mọi bài của chiến dịch đăng lên Page của chiến dịch
                db.FbPagePosts.Add(p);
            }
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            OpsLog.Agent("fanpage.campaign.create", u, kv: new { campaign = c.Id, c.Name, posts = slots.Count });
            return Results.Json(await CampOut(db, c, await db.UserNames()), J.Opts);
        });

        g.MapPut("/campaigns/{id:int}", async (int id, JsonObject b, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            u.RequireLead("Chỉ quản lý hoặc trưởng nhóm được sửa chiến dịch");
            var c = await GetCamp(db, id);
            ApplyCamp(c, b);
            await db.SaveChangesAsync();
            return Results.Json(await CampOut(db, c, await db.UserNames()), J.Opts);
        });

        // chạy chiến dịch: lên lịch mọi bài đã có nội dung và giờ hẹn trong tương lai
        g.MapPost("/campaigns/{id:int}/start", async (int id, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var u = await ctx.CurrentUser(db);
            var c = await GetCamp(db, id);
            var needReview = (await core.Settings()).Get("fbp_require_approval") == "1" && !u.SeesAll();
            var posts = await db.FbPagePosts.Where(x => x.CampaignId == id && (x.Status == "draft" || x.Status == "rejected")).ToListAsync();
            int scheduled = 0, noContent = 0, past = 0;
            foreach (var p in posts)
            {
                try { Validate(p, true); }
                catch (ApiError e) { if (e.Detail.Contains("hẹn đã qua") || e.Detail.Contains("hẹn")) past++; else noContent++; continue; }
                if (needReview) { p.Status = "pending"; }
                else { p.Status = "scheduled"; p.ApprovedBy ??= u.Id; p.ApprovedAt ??= Clock.Now; }
                p.UpdatedAt = Clock.Now; scheduled++;
            }
            if (scheduled > 0 || c.Status == "draft") c.Status = "running";
            c.UpdatedAt = Clock.Now;
            await db.SaveChangesAsync();
            OpsLog.Agent("fanpage.campaign.start", u, kv: new { campaign = id, scheduled, noContent, past });
            core.Poke.Send("fb");
            return Results.Json(new { scheduled, need_content = noContent, past, review = needReview }, J.Opts);
        });

        g.MapPost("/campaigns/{id:int}/end", async (int id, JsonObject b, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var u = await ctx.CurrentUser(db);
            u.RequireLead("Chỉ quản lý hoặc trưởng nhóm được kết thúc chiến dịch");
            var c = await GetCamp(db, id);
            var n = 0;
            if (b.Truthy("cancel_scheduled"))
                n = await db.FbPagePosts.Where(x => x.CampaignId == id && (x.Status == "scheduled" || x.Status == "pending"))
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "draft").SetProperty(x => x.UpdatedAt, Clock.Now));
            c.Status = "ended"; c.UpdatedAt = Clock.Now;
            await db.SaveChangesAsync();
            core.Poke.Send("fb");
            return Results.Json(new { ok = true, cancelled = n }, J.Opts);
        });

        g.MapDelete("/campaigns/{id:int}", async (int id, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            u.RequireLead("Chỉ quản lý hoặc trưởng nhóm được xóa chiến dịch");
            var c = await GetCamp(db, id);
            if (await db.FbPagePosts.AnyAsync(x => x.CampaignId == id && (x.Status == "published" || x.Status == "publishing")))
                throw ApiError.Bad("Chiến dịch đã có bài đăng lên Facebook — chọn Kết thúc thay vì xóa");
            await db.FbPagePosts.Where(x => x.CampaignId == id).ExecuteDeleteAsync();
            db.FbPageCampaigns.Remove(c);
            await db.SaveChangesAsync();
            OpsLog.Agent("fanpage.campaign.delete", u, LogLevel.Warning, new { campaign = id, c.Name });
            return Results.Json(new { ok = true }, J.Opts);
        });

        // hiệu quả các bài đã đăng của chiến dịch (số liệu Facebook, đệm 3 phút)
        g.MapGet("/campaigns/{id:int}/stats", async (int id, HttpContext ctx, AppDb db, OmniCore core, int? refresh) =>
        {
            await ctx.CurrentUser(db);
            if (refresh != 1 && CampStats.TryGetValue(id, out var hit) && Clock.Now - hit.At < TimeSpan.FromMinutes(3)) return Results.Json(hit.Data, J.Opts);
            await core.UsePage(await db.FbPageCampaigns.Where(x => x.Id == id).Select(x => x.PageId).FirstOrDefaultAsync());
            var posts = await db.FbPagePosts.AsNoTracking().Where(x => x.CampaignId == id && x.Status == "published" && x.FbPostId != null).Select(x => new { x.Id, x.FbPostId }).ToListAsync();
            var o = new JsonObject { ["posts"] = new JsonArray() };
            long rx = 0, cm = 0, sh = 0;
            string? error = null;
            foreach (var chunk in posts.Chunk(40))
            {
                try
                {
                    var res = await core.Graph(HttpMethod.Get, "", new() { ["ids"] = string.Join(",", chunk.Select(x => x.FbPostId)), ["fields"] = "reactions.summary(total_count).limit(0),comments.summary(total_count).limit(0),shares,permalink_url" });
                    foreach (var p in chunk)
                    {
                        var j = res[p.FbPostId!] as JsonObject; if (j is null) continue;
                        var r = j["reactions"]?["summary"]?["total_count"]?.GetValue<int>() ?? 0;
                        var c2 = j["comments"]?["summary"]?["total_count"]?.GetValue<int>() ?? 0;
                        var s2 = j["shares"]?["count"]?.GetValue<int>() ?? 0;
                        rx += r; cm += c2; sh += s2;
                        ((JsonArray)o["posts"]!).Add(new JsonObject { ["id"] = p.Id, ["reactions"] = r, ["comments"] = c2, ["shares"] = s2, ["engagement"] = r + c2 + s2, ["permalink"] = j.Str("permalink_url") });
                    }
                }
                catch (ChannelError e) { error = e.Message.Split(" — ")[0]; break; }
            }
            o["reactions"] = rx; o["comments"] = cm; o["shares"] = sh; o["engagement"] = rx + cm + sh; o["error"] = error;
            if (error is null) CampStats[id] = (Clock.Now, o);
            return Results.Json(o, J.Opts);
        });

        // AI soạn nội dung cho nhiều bài cùng lúc theo chủ đề từng bài
        g.MapPost("/campaigns/ai-plan", async (JsonObject b, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            await ctx.CurrentUser(db);
            var themes = (b["themes"] as JsonArray ?? []).Select(x => x?.ToString().Trim() ?? "").Take(20).ToList();
            if (themes.Count == 0) throw ApiError.Bad("Chưa có bài nào để soạn");
            var goal = b.Str("goal") ?? "engage";
            var goalTxt = new Dictionary<string, string> { ["awareness"] = "tăng nhận diện thương hiệu", ["sales"] = "thúc đẩy bán hàng, kêu gọi mua / liên hệ", ["engage"] = "tăng tương tác (thích, bình luận, chia sẻ)", ["recruit"] = "tuyển dụng", ["event"] = "quảng bá sự kiện" }.GetValueOrDefault(goal, "tăng tương tác");
            var sys = "Bạn là chuyên viên nội dung mạng xã hội cho doanh nghiệp Việt Nam. Viết các bài đăng Fanpage Facebook bằng tiếng Việt: tiêu đề thu hút, câu ngắn, emoji vừa phải, chia dòng dễ đọc, có lời kêu gọi hành động. " +
                      "Các bài phải KHÁC NHAU về góc tiếp cận và cách mở đầu, không lặp lại cấu trúc. Không bịa số liệu, giá hay cam kết không có trong thông tin được cung cấp. Không tự thêm hashtag của chiến dịch (hệ thống tự gắn).";
            var prompt = $"Chiến dịch: {b.Str("name")}\nMục tiêu: {goalTxt}\nMô tả / thông tin sản phẩm: {b.Str("brief")?.Trim().Trunc(1500)}\n\nViết đúng {themes.Count} bài đăng theo thứ tự, mỗi bài theo chủ đề tương ứng:\n" +
                         string.Join("\n", themes.Select((t, i) => $"{i + 1}. {(t.Length > 0 ? t : "tự do")}")) + "\n\nTrả về JSON {\"posts\": [nội dung bài 1, bài 2, ...]}.";
            var schema = JsonNode.Parse("""{"type":"object","properties":{"posts":{"type":"array","items":{"type":"string"}}},"required":["posts"],"additionalProperties":false}""")!.AsObject();
            try
            {
                var raw = await core.Ai.Ask(sys, prompt, 6000, schema);
                var posts = (JsonNode.Parse(raw)?["posts"] as JsonArray ?? []).Select(x => x?.ToString().Trim() ?? "").ToList();
                while (posts.Count < themes.Count) posts.Add("");
                return Results.Json(new { posts = posts.Take(themes.Count) }, J.Opts);
            }
            catch (AiError e) { throw ApiError.Bad(e.Message); }
            catch (System.Text.Json.JsonException) { throw ApiError.Bad("AI trả về định dạng không đúng — thử lại"); }
        });
    }
}
