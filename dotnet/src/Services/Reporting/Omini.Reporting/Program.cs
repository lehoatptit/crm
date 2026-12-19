// reporting-service: báo cáo case + KPI, xuất CSV, bảng điều khiển trang chủ (chỉ ĐỌC dữ liệu các schema khác).
using System.Text;
using Microsoft.EntityFrameworkCore;
using Omini.Reporting;
using Omini.Shared.Data;
using Omini.Shared.Domain;
using Omini.Shared.Web;

var builder = WebApplication.CreateBuilder(args);
builder.AddOmini("reporting");
var app = builder.Build();
app.UseOmini();
var api = app.MapGroup("/api");

static Filters F(HttpRequest r)
{
    string? Q(string k) => r.Query[k].ToString();
    return new Filters(Q("channel"), Q("agent_id"), Q("date_from"), Q("date_to"), Q("hour_from"), Q("hour_to"), Q("status"),
        Q("result"), Q("category"), Q("csat"), Q("q"), Q("fbpage"));
}

api.MapGet("/reports/cases", async (HttpContext ctx, AppDb db, int? page, int? size) =>
{
    var user = await ctx.CurrentUser(db);
    var rows = await Reports.Rows(db, user, F(ctx.Request));
    var c = await RoutingCfg.Load(db);
    var sla = RoutingCfg.Int(c, "sla_minutes") * 60;
    var byAgent = Reports.Group(rows, r => r.AgentId).Select(g =>
    {
        var d = new Dictionary<string, object?> { ["agent_id"] = g.Key, ["agent_name"] = g.Rows[0].AgentName ?? "Chưa có người nhận" };
        foreach (var (k, v) in Reports.Kpi(g.Rows, sla)) d[k] = v;
        return d;
    }).OrderByDescending(d => (int)d["cases"]!).ToList();
    var byChannel = Reports.Group(rows, r => r.Channel).Select(g =>
    {
        var d = new Dictionary<string, object?> { ["channel"] = g.Key, ["label"] = Labels.Of(g.Key) };
        foreach (var (k, v) in Reports.Kpi(g.Rows, sla)) d[k] = v;
        return d;
    }).OrderByDescending(d => (int)d["cases"]!).ToList();
    var sz = Math.Max(10, Math.Min(200, size ?? 50));
    var pg = Math.Max(1, page ?? 1);
    return Results.Json(new
    {
        total = rows.Count, page = pg, size = sz, truncated = rows.Count >= Reports.MaxRows,
        kpi = Reports.Kpi(rows, sla), by_agent = byAgent, by_channel = byChannel,
        by_hour = Enumerable.Range(0, 24).Select(h => rows.Count(r => r.Hour == h)),
        by_day = Reports.Group(rows, r => r.Day).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new { day = g.Key, cases = g.Rows.Count, csat_avg = Reports.Kpi(g.Rows, sla)["csat_avg"] }),
        items = rows.Skip((pg - 1) * sz).Take(sz).Select(r => r.Dict()),
        filters = new
        {
            categories = RoutingCfg.Categories(c), results = Labels.Results, channels = Labels.Channel,
            agents = user.SeesAll()
                ? (await db.Users.AsNoTracking().OrderBy(u => u.Name).Select(u => new { id = u.Id, name = u.Name }).ToListAsync())
                : [new { id = user.Id, name = user.Name }],
            all_agents = user.SeesAll(),
        },
    }, J.Opts);
});

static string Fmt(DateTime? d) => d is { } x ? (x + Clock.Vn).ToString("dd/MM/yyyy HH:mm:ss") : "";

api.MapGet("/reports/cases.csv", async (HttpContext ctx, AppDb db) =>
{
    var user = await ctx.CurrentUser(db);
    var rows = await Reports.Rows(db, user, F(ctx.Request));
    var sb = new StringBuilder("﻿");
    void Row(IEnumerable<object?> cells)
    {
        sb.AppendJoin(',', cells.Select(o =>
        {
            var c = o?.ToString() ?? "";
            return c.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + c.Replace("\"", "\"\"") + "\"" : c;
        }));
        sb.Append("\r\n");
    }
    Row(["Mã phiếu", "Mã phiên", "Khách hàng", "Liên hệ", "Kênh", "Nhân viên", "Mở lúc", "Nhận lúc", "Phản hồi đầu lúc",
        "Đóng lúc", "Chờ nhận (giây)", "Phản hồi đầu (giây)", "Thời gian xử lý (giây)", "Tin khách", "Tin nhân viên",
        "Số lần chuyển", "Phân loại", "Kết quả", "Ghi chú phiếu", "Điểm hài lòng", "Góp ý của khách"]);
    foreach (var r in rows)
    {
        var t = r.TicketEntity;
        Row([t?.Code ?? "", r.Code, r.Customer, r.Contact ?? "", r.ChannelLabel, r.AgentName ?? "",
            Fmt(r.OpenedAt), Fmt(r.ClaimedAt), Fmt(r.FirstResponseAt), Fmt(r.ClosedAt),
            r.WaitSec, r.FirstResponseSec, r.HandleSec, r.MsgsIn, r.MsgsOut, r.Transfers,
            t?.Category ?? "", t is null ? "" : Labels.Results.GetValueOrDefault(t.Result, t.Result), t?.Note ?? "",
            r.Csat, r.CsatComment ?? ""]);
    }
    ctx.Response.Headers.ContentDisposition = $"attachment; filename=\"bao-cao-case-{Clock.VnNow:yyyyMMdd-HHmm}.csv\"";
    return Results.Text(sb.ToString(), "text/csv; charset=utf-8", Encoding.UTF8);
});

CommentReports.Map(api);

api.MapGet("/home", async (HttpContext ctx, AppDb db, string? page) => Results.Json(await Home.Build(await ctx.CurrentUser(db), db, page == "all" ? null : page), J.Opts));

app.Run();
