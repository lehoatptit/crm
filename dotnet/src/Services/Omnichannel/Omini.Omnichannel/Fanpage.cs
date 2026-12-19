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
        g.MapGet("/posts", async (HttpContext ctx, AppDb db, string? status, string? month) =>
        {
            var u = await ctx.CurrentUser(db);
            var q = db.FbPagePosts.AsNoTracking().AsQueryable();
            if (!u.SeesAll()) q = q.Where(x => x.CreatedBy == u.Id);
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
        g.MapPost("/posts", async (JsonObject b, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            var p = new FbPagePost { CreatedBy = u.Id, CreatedAt = Clock.Now };
            Apply(p, b, u);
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
            var needReview = (await core.Settings()).Get("fbp_require_approval") == "1" && !u.SeesAll();
            Validate(p, mode == "schedule");
            if (mode == "review" || (needReview && mode != "review"))
            {
                p.Status = "pending"; p.RejectReason = null;
                await db.SaveChangesAsync();
                core.Poke.Send("fb");
                return Results.Json(await Out(db, p, await db.UserNames()), J.Opts);
            }
            if (mode == "schedule") { p.Status = "scheduled"; p.ApprovedBy ??= u.Id; p.ApprovedAt ??= Clock.Now; }
            else { p.ScheduledAt = null; p.Status = "publishing"; p.ApprovedBy ??= u.Id; p.ApprovedAt ??= Clock.Now; }
            await db.SaveChangesAsync();
            if (mode != "schedule") await core.PublishPagePost(p);
            OpsLog.Agent("fanpage.submit", u, kv: new { post = p.Id, mode, status = p.Status });
            core.Poke.Send("fb");
            return Results.Json(await Out(db, p, await db.UserNames()), J.Opts);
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
        g.MapGet("/settings", async (HttpContext ctx, AppDb db, OmniCore core) =>
        {
            await ctx.CurrentUser(db);
            var c = await core.Settings(true);
            var (name, scopes, err) = await core.FbScopes();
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
                connected = !string.IsNullOrEmpty(c.Get("fb_page_token")), page_name = name, page_id = c.Get("fb_page_id"), error = err, permissions = need, public_url = Omini.Shared.Files.FileStore.PublicBase,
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

        // ============================================================ tổng quan
        g.MapGet("/overview", async (HttpContext ctx, AppDb db, OmniCore core, int? days, int? refresh) =>
        {
            await ctx.CurrentUser(db);
            try { return Results.Json(await core.FanpageOverview(days ?? 14, refresh == 1), J.Opts); }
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
}
