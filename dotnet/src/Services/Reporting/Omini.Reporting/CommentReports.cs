using System.Text;
using Microsoft.EntityFrameworkCore;
using Omini.Shared.Data;
using Omini.Shared.Domain;
using Omini.Shared.Web;

namespace Omini.Reporting;

/// <summary>Báo cáo xử lý bình luận Fanpage Facebook — cùng nguồn số liệu (CommentStats) với tổng quan và giám sát.</summary>
public static class CommentReports
{
    static string Fmt(DateTime? d) => d is { } x ? (x + Clock.Vn).ToString("dd/MM/yyyy HH:mm:ss") : "";

    static async Task<(DateTime From, DateTime To, int? Agent)> Scope(HttpContext ctx, User user)
    {
        var q = ctx.Request.Query;
        var lo = Reports.Dt(q["date_from"]) ?? Clock.VnMidnightUtc(6);
        var hi = Reports.Dt(q["date_to"], true) ?? Clock.VnMidnightUtc(-1);
        if ((hi - lo).TotalDays > 366) throw ApiError.Bad("Khoảng thời gian tối đa 366 ngày");
        int? agent = user.SeesAll() ? (int.TryParse(q["agent_id"], out var a) ? a : null) : user.Id; // nhân viên chỉ xem phần của mình
        await Task.CompletedTask;
        return (lo, hi, agent);
    }

    sealed record Item(FbComment C, string? PostText, string? Permalink, string? ReplyText, DateTime? ReplyAt);

    static async Task<List<Item>> Items(AppDb db, DateTime lo, DateTime hi, int? agent, string? status, string? q, int take, int skip = 0, string? page = null)
    {
        var cq = from c in db.FbComments.AsNoTracking()
                 join p0 in db.FbPosts.AsNoTracking() on c.PostId equals p0.Id into pj
                 from p in pj.DefaultIfEmpty()
                 where !c.IsPage && c.Status != "removed" && c.CreatedTime >= lo && c.CreatedTime < hi
                 select new { c, p };
        if (agent is int a) cq = cq.Where(x => x.c.AssigneeId == a || x.c.RepliedBy == a);
        if (!string.IsNullOrEmpty(page) && page != "all") cq = cq.Where(x => x.p != null && x.p.PageId == page);
        if (status == "pending") cq = cq.Where(x => x.c.Status == "new");
        else if (status == "replied") cq = cq.Where(x => x.c.Status == "replied");
        else if (status == "done") cq = cq.Where(x => x.c.Status == "done");
        else if (status == "auto") cq = cq.Where(x => x.c.Status == "replied" && x.c.RepliedBy == null);
        if (!string.IsNullOrWhiteSpace(q)) { var like = $"%{q.Trim()}%"; cq = cq.Where(x => EF.Functions.ILike(x.c.Message!, like) || EF.Functions.ILike(x.c.FromName!, like)); }
        var rows = await cq.OrderByDescending(x => x.c.CreatedTime).Skip(skip).Take(take).ToListAsync();
        var threads = rows.Select(x => x.c.ParentFbId ?? x.c.FbId).Distinct().ToList();
        var replies = await db.FbComments.AsNoTracking().Where(r => r.IsPage && r.ParentFbId != null && threads.Contains(r.ParentFbId)).OrderBy(r => r.CreatedTime)
            .Select(r => new { r.ParentFbId, r.CreatedTime, r.Message }).ToListAsync();
        return rows.Select(x =>
        {
            var rp = replies.FirstOrDefault(r => r.ParentFbId == (x.c.ParentFbId ?? x.c.FbId) && r.CreatedTime >= x.c.CreatedTime);
            return new Item(x.c, x.p?.Message, x.p?.Permalink, rp?.Message, rp?.CreatedTime);
        }).ToList();
    }

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/reports/comments", async (HttpContext ctx, AppDb db, int? page, string? status, string? q, string? pg) =>
        {
            var user = await ctx.CurrentUser(db);
            var (lo, hi, agent) = await Scope(ctx, user);
            var sla = RoutingCfg.Int(await RoutingCfg.Load(db), "sla_minutes") * 60;
            var pgf = pg == "all" ? null : pg;
            var r = await CommentStats.Compute(db, lo, hi, sla, agent, pgf);
            var ofPage = string.IsNullOrEmpty(pgf) ? null : db.FbPosts.Where(p => p.PageId == pgf).Select(p => p.Id);
            var names = await db.UserNames();
            var byAgent = r.Agents.Values.OrderByDescending(a => a.Handled).ThenByDescending(a => a.Pending).Select(a => new Dictionary<string, object?>
            {
                ["agent_id"] = a.Id, ["agent_name"] = names.Get(a.Id) ?? $"#{a.Id}", ["handled"] = a.Handled, ["replies"] = a.Replies, ["done"] = a.Done,
                ["pending"] = a.Pending, ["overdue"] = a.Overdue, ["avg_first_response_sec"] = a.FrtSec, ["oldest_wait_sec"] = a.OldestSec,
            }).ToList();

            // theo ngày / giờ (giờ Việt Nam)
            var rq = db.FbComments.AsNoTracking().Where(c => !c.IsPage && c.Status != "removed" && c.CreatedTime >= lo && c.CreatedTime < hi
                && (agent == null || c.AssigneeId == agent || c.RepliedBy == agent));
            if (ofPage is not null) rq = rq.Where(c => ofPage.Contains(c.PostId));
            var recvAt = await rq.Select(c => c.CreatedTime).ToListAsync();
            var hq = db.FbComments.AsNoTracking().Where(c => !c.IsPage && c.RepliedBy != null && c.RepliedAt >= lo && c.RepliedAt < hi && (agent == null || c.RepliedBy == agent));
            if (ofPage is not null) hq = hq.Where(c => ofPage.Contains(c.PostId));
            var handAt = await hq.Select(c => c.RepliedAt!.Value).ToListAsync();
            string Day(DateTime t) => (t + Clock.Vn).ToString("yyyy-MM-dd");
            var days = recvAt.Select(Day).Concat(handAt.Select(Day)).Distinct().OrderBy(x => x, StringComparer.Ordinal)
                .Select(d => new { day = d, received = recvAt.Count(t => Day(t) == d), handled = handAt.Count(t => Day(t) == d) }).ToList();
            var byHour = Enumerable.Range(0, 24).Select(h => recvAt.Count(t => (t + Clock.Vn).Hour == h)).ToList();

            // theo bài viết
            var postQ = db.FbPosts.AsNoTracking().AsQueryable();
            if (!string.IsNullOrEmpty(pgf)) postQ = postQ.Where(p => p.PageId == pgf);
            var pq = from c in db.FbComments.AsNoTracking() join p in postQ on c.PostId equals p.Id
                     where !c.IsPage && c.Status != "removed" && c.CreatedTime >= lo && c.CreatedTime < hi && (agent == null || c.AssigneeId == agent || c.RepliedBy == agent)
                     group c by new { p.Id, p.Message, p.Permalink } into g
                     select new { g.Key.Id, g.Key.Message, g.Key.Permalink, N = g.Count(), Pending = g.Count(x => x.Status == "new"), Handled = g.Count(x => x.Status == "replied" || x.Status == "done") };
            var byPost = (await pq.OrderByDescending(x => x.N).Take(15).ToListAsync()).Select(x => new { id = x.Id, text = (x.Message ?? "").Length > 90 ? x.Message![..90] + "…" : x.Message, permalink = x.Permalink, comments = x.N, handled = x.Handled, pending = x.Pending }).ToList();

            var sz = 50; var pg0 = Math.Max(1, page ?? 1);
            var items = await Items(db, lo, hi, agent, status, q, sz, (pg0 - 1) * sz, pgf);
            return Results.Json(new
            {
                kpi = r.Dict(), by_agent = byAgent, by_day = days, by_hour = byHour, by_post = byPost, page = pg0, size = sz, total = r.Received,
                items = items.Select(i => Dict(i, names, sla)).ToList(), all_agents = user.SeesAll(),
                agents = user.SeesAll() ? await db.Users.AsNoTracking().OrderBy(u => u.Name).Select(u => new { id = u.Id, name = u.Name }).ToListAsync() : [new { id = user.Id, name = user.Name }],
            }, J.Opts);
        });

        api.MapGet("/reports/comments.csv", async (HttpContext ctx, AppDb db, string? status, string? q, string? pg) =>
        {
            var user = await ctx.CurrentUser(db);
            var (lo, hi, agent) = await Scope(ctx, user);
            var names = await db.UserNames();
            var sb = new StringBuilder("﻿");
            void Row(IEnumerable<object?> cells)
            {
                sb.AppendJoin(',', cells.Select(o => { var c = o?.ToString() ?? ""; return c.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + c.Replace("\"", "\"\"") + "\"" : c; }));
                sb.Append("\r\n");
            }
            Row(["Lúc khách bình luận", "Khách hàng", "Bài viết", "Nội dung bình luận", "Trạng thái", "Nhân viên phụ trách", "Người xử lý", "Xử lý lúc", "Phản hồi đầu (giây)", "Nội dung trả lời", "Có đính kèm"]);
            foreach (var i in await Items(db, lo, hi, agent, status, q, 50000, 0, pg))
            {
                var c = i.C;
                Row([Fmt(c.CreatedTime), c.FromName ?? "", (i.PostText ?? "").Replace("\n", " "), (c.Message ?? "").Replace("\n", " "), StatusLabel(c), names.Get(c.AssigneeId) ?? "", names.Get(c.RepliedBy) ?? "",
                    Fmt(c.RepliedAt), c.RepliedAt is { } r && c.Status == "replied" ? (int)(r - c.CreatedTime).TotalSeconds : "", (i.ReplyText ?? "").Replace("\n", " "), c.AttachmentType ?? ""]);
            }
            ctx.Response.Headers.ContentDisposition = $"attachment; filename=\"bao-cao-binh-luan-{Clock.VnNow:yyyyMMdd-HHmm}.csv\"";
            return Results.Text(sb.ToString(), "text/csv; charset=utf-8", Encoding.UTF8);
        });
    }

    static string StatusLabel(FbComment c) => c.Status switch
    {
        "new" => "Chờ xử lý", "done" => "Đã xử lý (không trả lời)", "hidden" => "Đã ẩn",
        "replied" => c.RepliedBy is null ? "Đã trả lời (tự động / trực tiếp trên Facebook)" : "Đã trả lời", _ => c.Status,
    };

    static Dictionary<string, object?> Dict(Item i, Dictionary<int, string> names, int sla)
    {
        var c = i.C;
        return new()
        {
            ["id"] = c.Id, ["post_id"] = c.PostId, ["post_text"] = i.PostText is { Length: > 80 } t ? t[..80] + "…" : i.PostText, ["permalink"] = i.Permalink,
            ["from_name"] = c.FromName, ["message"] = c.Message, ["attachment_type"] = c.AttachmentType, ["created_time"] = c.CreatedTime, ["status"] = c.Status, ["status_label"] = StatusLabel(c),
            ["assignee_name"] = names.Get(c.AssigneeId), ["handled_by"] = names.Get(c.RepliedBy), ["handled_at"] = c.RepliedAt, ["reply_text"] = i.ReplyText,
            ["response_sec"] = c.RepliedAt is { } r && c.Status == "replied" && c.RepliedBy != null ? (int)(r - c.CreatedTime).TotalSeconds : null,
            ["wait_sec"] = c.Status == "new" ? (int)(Clock.Now - c.CreatedTime).TotalSeconds : null, ["overdue"] = c.Status == "new" && (Clock.Now - c.CreatedTime).TotalSeconds > (sla > 0 ? sla : 900),
        };
    }
}
