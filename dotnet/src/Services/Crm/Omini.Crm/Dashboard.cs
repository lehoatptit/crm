using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Omini.Shared.Data;
using Omini.Shared.Web;

namespace Omini.Crm;

/// <summary>Số liệu bán hàng tổng quan (GET /api/dashboard) — cũng là ngữ cảnh cho trợ lý AI.</summary>
public static class Dashboard
{
    public static async Task<JsonObject> Build(User user, AppDb db)
    {
        var today = Clock.VnToday;
        var monthStart = new DateTime(today.Year, today.Month, 1) - Clock.Vn; // mốc đầu tháng giờ VN, quy về UTC để so với cột thời gian trong CSDL
        var deals = await Crud.Scoped(db.Deals.AsNoTracking(), user).OrderBy(d => d.Id).ToListAsync();
        var leads = await Crud.Scoped(db.Leads.AsNoTracking(), user).OrderBy(d => d.Id).ToListAsync();

        var byStage = new JsonObject();
        foreach (var d in deals)
        {
            var s = byStage[d.Stage] as JsonObject ?? (JsonObject)(byStage[d.Stage] = new JsonObject { ["count"] = 0, ["value"] = 0.0 });
            s["count"] = s["count"]!.GetValue<int>() + 1;
            s["value"] = s["value"]!.GetValue<double>() + d.Value;
        }
        var leadStatus = new JsonObject();
        var leadSource = new JsonObject();
        foreach (var l in leads)
        {
            leadStatus[l.Status] = (leadStatus[l.Status]?.GetValue<int>() ?? 0) + 1;
            var src = string.IsNullOrEmpty(l.Source) ? "Khác" : l.Source;
            leadSource[src] = (leadSource[src]?.GetValue<int>() ?? 0) + 1;
        }
        var wonMonth = deals.Where(d => d.Stage == "won" && d.UpdatedAt >= monthStart).Sum(d => d.Value);
        var openPipeline = deals.Where(d => d.Stage is not ("won" or "lost")).Sum(d => d.Value);
        var closed = deals.Where(d => d.Stage is "won" or "lost").ToList();
        var winRate = closed.Count > 0 ? (int)Math.Round(100.0 * closed.Count(d => d.Stage == "won") / closed.Count) : 0;

        var revenue = new JsonArray();
        for (var i = 5; i >= 0; i--)
        {
            var m = new DateTime(today.Year, today.Month, 1).AddMonths(-i);
            revenue.Add(new JsonObject
            {
                ["month"] = $"{m.Month:00}/{m.Year}",
                ["value"] = deals.Where(d => d.Stage == "won" && (d.UpdatedAt + Clock.Vn).Year == m.Year && (d.UpdatedAt + Clock.Vn).Month == m.Month).Sum(d => d.Value),
            });
        }

        var names = await db.UserNames();
        var top = new List<(int? Owner, double Value)>();
        foreach (var d in deals.Where(d => d.Stage == "won"))
        {
            var idx = top.FindIndex(t => t.Owner == d.OwnerId);
            if (idx < 0) top.Add((d.OwnerId, d.Value)); else top[idx] = (d.OwnerId, top[idx].Value + d.Value);
        }
        var topSales = top.OrderByDescending(t => t.Value).Take(5).Select(t => new { name = names.Get(t.Owner) ?? "—", value = t.Value });

        var tasksQ = Crud.Scoped(db.Tasks.AsNoTracking(), user).Where(t => !t.Done);
        var in7 = today.AddDays(7);
        var upcoming = await tasksQ.Where(t => t.DueDate != null && t.DueDate <= in7).OrderBy(t => t.DueDate).Take(10).ToListAsync();
        var actsQ = db.Activities.AsNoTracking();
        if (!user.SeesAll()) actsQ = actsQ.Where(a => a.UserId == user.Id);
        var acts = await actsQ.OrderByDescending(a => a.Id).Take(10).ToListAsync();

        return new JsonObject
        {
            ["customers"] = await Crud.Scoped(db.Customers, user).CountAsync(),
            ["leads"] = leads.Count,
            ["new_leads_month"] = leads.Count(l => l.CreatedAt >= monthStart),
            ["open_deals"] = deals.Count(d => d.Stage is not ("won" or "lost")),
            ["open_pipeline"] = openPipeline,
            ["won_month"] = wonMonth,
            ["win_rate"] = winRate,
            ["overdue_tasks"] = await tasksQ.CountAsync(t => t.DueDate < today),
            ["by_stage"] = byStage,
            ["lead_status"] = leadStatus,
            ["lead_source"] = leadSource,
            ["revenue"] = revenue,
            ["top_sales"] = J.Node(topSales.ToList()),
            ["upcoming_tasks"] = new JsonArray(upcoming.Select(t => (JsonNode)J.Obj(t)).ToArray()),
            ["recent_activities"] = new JsonArray(acts.Select(a => (JsonNode)J.Merge(a, new { user_name = names.Get(a.UserId) })).ToArray()),
        };
    }
}
