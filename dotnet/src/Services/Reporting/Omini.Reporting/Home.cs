using Microsoft.EntityFrameworkCore;
using Omini.Shared.Data;
using Omini.Shared.Domain;
using Omini.Shared.Web;

namespace Omini.Reporting;

/// <summary>Bảng điều khiển trang chủ theo vai trò (home.py).</summary>
public static class Home
{
    const int BusyAlertMin = 30; // cảnh báo nhân viên Bận quá lâu

    static object ConvItem(Conversation c, DateTime now, Dictionary<int, string> names) => new Dictionary<string, object?>
    {
        ["id"] = c.Id, ["name"] = c.Name.NullIfEmpty() ?? "Khách", ["avatar"] = c.Avatar, ["channel"] = c.Channel, ["channel_label"] = Labels.Of(c.Channel),
        ["last_text"] = c.LastText, ["unread"] = c.Unread, ["vip"] = c.Vip, ["priority"] = c.Priority == 0 ? 1 : c.Priority,
        ["owner_name"] = names.Get(c.OwnerId),
        ["wait_sec"] = c.WaitingSince is { } w ? (int)(now - w).TotalSeconds : null,
        ["sla_left_sec"] = c.SlaDueAt is { } s ? (int)(s - now).TotalSeconds : null,
        ["last_message_at"] = c.LastMessageAt,
    };

    static readonly string[] BriefKeys = ["cases", "closed", "open", "resolution_rate", "avg_wait_sec", "avg_first_response_sec", "avg_handle_sec",
        "sla_met_rate", "csat_avg", "csat_rate", "surveys_answered", "msgs_in", "msgs_out", "transfer_rate", "no_response"];

    static string Wait(int sec) => sec < 3600 ? $"{Math.Max(1, sec / 60)} phút" : sec < 86400 ? $"{sec / 3600} giờ" : $"{sec / 86400} ngày";

    static Dictionary<string, object?> Brief(Dictionary<string, object?> k) => BriefKeys.ToDictionary(x => x, x => k.GetValueOrDefault(x));

    static async Task<Dictionary<string, int>> PresenceToday(AppDb db, int uid, DateTime day, DateTime now)
    {
        var t = new Dictionary<string, int> { ["online"] = 0, ["busy"] = 0, ["offline"] = 0 };
        foreach (var r in await db.PresenceLogs.AsNoTracking().Where(p => p.UserId == uid && (p.EndedAt == null || p.EndedAt >= day)).ToListAsync())
            t[r.Status] = t.GetValueOrDefault(r.Status) + (int)Math.Max(0, ((r.EndedAt ?? now) - (r.StartedAt > day ? r.StartedAt : day)).TotalSeconds);
        return t;
    }

    public static async Task<Dictionary<string, object?>> Build(User user, AppDb db, string? page = null)
    {
        var now = Clock.Now;
        var lead = user.SeesAll();
        var c = await RoutingCfg.Load(db);
        var sla = RoutingCfg.Int(c, "sla_minutes") * 60;
        var names = await db.UserNames();
        var todayD = Clock.VnToday;
        var (day, yday) = (Clock.VnMidnightUtc(), Clock.VnMidnightUtc(1));

        // --- KPI case: hôm nay / hôm qua cùng giờ / 7 ngày
        var rows7 = await Reports.Rows(db, user, new Filters(AgentId: lead ? "" : user.Id.ToString(), DateFrom: todayD.AddDays(-6).ToString("yyyy-MM-dd")));
        var today = rows7.Where(r => r.OpenedAt >= day).ToList();
        var sameTimeYday = now.AddDays(-1);
        var yrows = rows7.Where(r => yday <= r.OpenedAt && r.OpenedAt < sameTimeYday).ToList();
        var (kToday, kYday) = (Reports.Kpi(today, sla), Reports.Kpi(yrows, sla));
        var trend = new List<object>();
        for (var i = 6; i >= 0; i--)
        {
            var d = todayD.AddDays(-i).ToString("yyyy-MM-dd");
            var rs = rows7.Where(r => r.Day == d).ToList();
            var k = Reports.Kpi(rs, sla);
            trend.Add(new { day = d, cases = rs.Count, closed = k["closed"], csat_avg = k["csat_avg"], sla_met_rate = k["sla_met_rate"] });
        }
        var byHour = Enumerable.Range(0, 24).Select(h => today.Count(r => r.Hour == h)).ToList();
        var byHourYday = Enumerable.Range(0, 24).Select(h => rows7.Count(r => yday <= r.OpenedAt && r.OpenedAt < day && r.Hour == h)).ToList();
        var byChannel = Reports.Group(today, r => r.Channel).Select(g => new { channel = g.Key, label = Labels.Of(g.Key), cases = g.Rows.Count })
            .OrderByDescending(x => x.cases).ToList();
        var feedback = rows7.Where(r => r.Csat is not null).OrderByDescending(r => r.ClosedAt ?? r.OpenedAt).Take(6).ToList();

        // --- bình luận Fanpage (cùng bộ đếm với báo cáo và giám sát)
        var callsBy = await ChannelStats.Calls(db, day);
        var msgsBy = await ChannelStats.MsgOut(db, day);
        var cm = await CommentStats.Compute(db, day, day.AddDays(1), sla, lead ? null : user.Id, page);
        var cmY = await CommentStats.Compute(db, yday, sameTimeYday, sla, lead ? null : user.Id, page);
        var ofPage = string.IsNullOrEmpty(page) ? null : db.FbPosts.Where(p => p.PageId == page).Select(p => p.Id);
        var d7 = Clock.VnMidnightUtc(6);
        var rq = db.FbComments.AsNoTracking().Where(x => !x.IsPage && x.RepliedBy != null && x.RepliedAt >= d7);
        if (ofPage is not null) rq = rq.Where(x => ofPage.Contains(x.PostId));
        if (!lead) rq = rq.Where(x => x.RepliedBy == user.Id);
        var handledAt = await rq.Select(x => x.RepliedAt!.Value).ToListAsync();
        var gq = db.FbComments.AsNoTracking().Where(x => !x.IsPage && x.Status != "removed" && x.CreatedTime >= d7);
        if (ofPage is not null) gq = gq.Where(x => ofPage.Contains(x.PostId));
        if (!lead) gq = gq.Where(x => x.AssigneeId == user.Id || x.RepliedBy == user.Id);
        var gotAt = await gq.Select(x => x.CreatedTime).ToListAsync();
        string VD(DateTime t) => (t + Clock.Vn).ToString("yyyy-MM-dd");
        var cTrend = Enumerable.Range(0, 7).Select(i => todayD.AddDays(i - 6).ToString("yyyy-MM-dd"))
            .Select(d => new { day = d, received = gotAt.Count(t => VD(t) == d), handled = handledAt.Count(t => VD(t) == d) }).ToList();

        // --- hội thoại đang mở / hàng chờ
        var openQ = db.Conversations.AsNoTracking().Where(x => x.Status == "open");
        var queueConvs = await openQ.Where(x => x.OwnerId == null).OrderBy(x => x.WaitingSince == null).ThenBy(x => x.WaitingSince).Take(200).ToListAsync();
        var waits = queueConvs.Where(x => x.WaitingSince is not null).Select(x => (int)(now - x.WaitingSince!.Value).TotalSeconds).ToList();
        var queue = new Dictionary<string, object?>
        {
            ["count"] = queueConvs.Count,
            ["oldest_wait_sec"] = waits.Count > 0 ? waits.Max() : null,
            ["overdue"] = queueConvs.Count(x => x.SlaDueAt is not null && x.SlaDueAt < now),
            // tự động phân bổ: nhân viên chỉ thấy số lượng, không thấy nội dung khách chưa giao cho mình
            ["items"] = lead || RoutingCfg.ClaimMode(c) ? queueConvs.Take(6).Select(x => ConvItem(x, now, names)).ToList() : new List<object>(),
        };

        // --- việc cần làm
        var due = todayD.AddDays(2);
        var tasks = await db.Tasks.AsNoTracking().Where(t => !t.Done && t.OwnerId == user.Id && t.DueDate != null && t.DueDate <= due)
            .OrderBy(t => t.DueDate).Take(8).ToListAsync();
        var tasksOut = tasks.Select(t => new
        {
            id = t.Id, title = t.Title, due_date = t.DueDate, priority = t.Priority, overdue = t.DueDate < todayD,
            related_type = t.RelatedType, related_id = t.RelatedId,
        }).ToList();

        // --- kinh doanh (tháng này)
        var monthStart = new DateTime(todayD.Year, todayD.Month, 1) - Clock.Vn;
        var dq = db.Deals.AsNoTracking();
        if (!lead) dq = dq.Where(d => d.OwnerId == user.Id || d.OwnerId == null);
        var deals = await dq.ToListAsync();
        var sales = new
        {
            won_month = deals.Where(d => d.Stage == "won" && d.UpdatedAt >= monthStart).Sum(d => d.Value),
            won_count = deals.Count(d => d.Stage == "won" && d.UpdatedAt >= monthStart),
            open_pipeline = deals.Where(d => d.Stage is not ("won" or "lost")).Sum(d => d.Value),
            open_deals = deals.Count(d => d.Stage is not ("won" or "lost")),
        };

        var outp = new Dictionary<string, object?>
        {
            ["now"] = now, ["role"] = lead ? "lead" : "agent", ["sla_sec"] = sla != 0 ? sla : null,
            ["claim_mode"] = RoutingCfg.ClaimMode(c), ["in_business_hours"] = RoutingCfg.InBusinessHours(c),
            ["kpi"] = Brief(kToday), ["kpi_yday"] = Brief(kYday), ["csat_dist"] = kToday["csat_dist"],
            ["trend"] = trend, ["by_hour"] = byHour, ["by_hour_yday"] = byHourYday, ["by_channel"] = byChannel,
            ["feedback"] = feedback.Select(r => new
            {
                code = r.Code, customer = r.Customer, agent_name = r.AgentName, channel = r.Channel, score = r.Csat, comment = r.CsatComment,
                conversation_id = r.ConversationId, at = r.ClosedAt ?? r.OpenedAt,
            }).ToList(),
            ["queue"] = queue, ["tasks"] = tasksOut, ["sales"] = sales,
            ["comments"] = new { today = cm.Dict(), yday = cmY.Dict(), trend = cTrend },
        };

        if (!lead)
        {
            var mine = await openQ.Where(x => x.OwnerId == user.Id).OrderBy(x => x.WaitingSince == null).ThenBy(x => x.WaitingSince)
                .ThenByDescending(x => x.LastMessageAt).ToListAsync();
            // xếp hạng trong ngày theo số case đã đóng (chỉ trả thứ hạng — không lộ dữ liệu người khác)
            var closedBy = await db.Sessions.Where(s => s.ClosedAt >= day && s.AgentId != null).GroupBy(s => s.AgentId!.Value)
                .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            var myClosed = closedBy.GetValueOrDefault(user.Id);
            outp["me"] = new
            {
                presence = user.Presence.NullIfEmpty() ?? "offline", reason = user.PresenceReason, since = user.PresenceSince,
                max_chats = user.MaxChats, accept_chats = user.AcceptChats, time = await PresenceToday(db, user.Id, day, now),
                rank = myClosed != 0 ? 1 + closedBy.Values.Count(v => v > myClosed) : (int?)null, ranked = closedBy.Count,
                msgs_out_today = (await ChannelStats.MsgOut(db, day)).GetValueOrDefault(user.Id),
                calls_today = callsBy.GetValueOrDefault(user.Id)?.Total ?? 0, calls_answered_today = callsBy.GetValueOrDefault(user.Id)?.Answered ?? 0, talk_sec_today = callsBy.GetValueOrDefault(user.Id)?.TalkSec ?? 0,
                comments_handled_today = cm.Handled, comments_replies_today = cm.Replies, comments_pending = cm.Pending, comments_overdue = cm.Overdue,
            };
            outp["mine"] = new
            {
                count = mine.Count, waiting = mine.Count(x => x.WaitingSince is not null),
                overdue = mine.Count(x => x.SlaDueAt is not null && x.SlaDueAt < now),
                items = mine.Take(8).Select(x => ConvItem(x, now, names)).ToList(),
            };
            return outp;
        }

        // ---------------- quản lý
        var agents = await db.Users.AsNoTracking().Where(u => u.Active && u.AcceptChats).OrderBy(u => u.Name).ToListAsync();
        var openBy = await db.Conversations.Where(x => x.Status == "open" && x.OwnerId != null).GroupBy(x => x.OwnerId!.Value)
            .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        var board = Reports.Group(today, r => r.AgentId).Where(g => g.Key is not null)
            .ToDictionary(g => g.Key!.Value, g => Brief(Reports.Kpi(g.Rows, sla)));
        var sessBy = await SessionStats.Today(db, day, sla);
        var team = agents.Select(u =>
        {
            var k = board.GetValueOrDefault(u.Id) ?? [];
            var ss = sessBy.GetValueOrDefault(u.Id); // cùng nguồn với Giám sát nhân viên
            return new Dictionary<string, object?>
            {
                ["id"] = u.Id, ["name"] = u.Name, ["role"] = u.Role, ["presence"] = u.Presence.NullIfEmpty() ?? "offline", ["reason"] = u.PresenceReason,
                ["since"] = u.PresenceSince, ["open"] = openBy.GetValueOrDefault(u.Id), ["max_chats"] = u.MaxChats,
                ["cases"] = ss?.Sessions ?? 0, ["closed"] = ss?.Closed ?? 0,
                ["avg_first_response_sec"] = ss?.FrtSec, ["sla_met_rate"] = ss?.SlaMetRate,
                ["csat_avg"] = k.GetValueOrDefault("csat_avg"), ["resolution_rate"] = k.GetValueOrDefault("resolution_rate"),
                ["calls"] = callsBy.GetValueOrDefault(u.Id)?.Total ?? 0, ["calls_answered"] = callsBy.GetValueOrDefault(u.Id)?.Answered ?? 0, ["talk_sec"] = callsBy.GetValueOrDefault(u.Id)?.TalkSec ?? 0,
                ["msgs_out"] = msgsBy.GetValueOrDefault(u.Id),
                ["comments_handled"] = cm.Agents.GetValueOrDefault(u.Id)?.Handled ?? 0, ["comments_replies"] = cm.Agents.GetValueOrDefault(u.Id)?.Replies ?? 0,
                ["comments_pending"] = cm.Agents.GetValueOrDefault(u.Id)?.Pending ?? 0, ["comments_frt"] = cm.Agents.GetValueOrDefault(u.Id)?.FrtSec,
            };
        }).ToList();
        var pres = new[] { "online", "busy", "offline" }.ToDictionary(p => p, p => team.Count(t => (string)t["presence"]! == p));
        var online = team.Where(t => (string)t["presence"]! == "online").ToList();
        var capacity = online.Sum(t => (int)t["max_chats"]!);
        var load = online.Sum(t => (int)t["open"]!);
        var allOpen = await openQ.Where(x => x.WaitingSince != null).OrderBy(x => x.SlaDueAt == null).ThenBy(x => x.SlaDueAt).ToListAsync();
        var overdue = allOpen.Where(x => x.SlaDueAt is not null && x.SlaDueAt < now).ToList();

        var alerts = new List<object>();
        object Alert(string level, string icon, string title, string text, string href) => new { level, icon, title, text, href };
        if (overdue.Count > 0)
            alerts.Add(Alert("bad", "clock", $"{overdue.Count} khách quá hạn SLA phản hồi",
                string.Join(", ", overdue.Take(3).Select(x => x.Name.NullIfEmpty() ?? "Khách")) + (overdue.Count > 3 ? "..." : ""), $"#/inbox?c={overdue[0].Id}"));
        var qCount = (int)queue["count"]!;
        var oldest = queue["oldest_wait_sec"] as int?;
        if (qCount != 0 && pres["online"] == 0)
            alerts.Add(Alert("bad", "users", "Có khách chờ nhưng không nhân viên nào Sẵn sàng", $"{qCount} khách trong hàng chờ", "#/monitor"));
        else if (oldest is int ow && ow != 0 && sla != 0 && ow > sla)
            alerts.Add(Alert("warn", "inbox", "Hàng chờ đang bị dồn", $"{qCount} khách chưa có người nhận", "#/routing"));
        foreach (var t in team)
            if ((string)t["presence"]! == "busy" && t["since"] is DateTime since && (now - since).TotalSeconds > BusyAlertMin * 60)
                alerts.Add(Alert("warn", "monitor", $"{t["name"]} Bận {(int)((now - since).TotalSeconds / 60)} phút", (t["reason"] as string).NullIfEmpty() ?? "Không ghi lý do", "#/monitor"));
        var low = today.Where(r => r.Csat is not null && r.Csat <= 2).ToList();
        if (low.Count > 0)
            alerts.Add(Alert("bad", "star", $"{low.Count} đánh giá không hài lòng hôm nay",
                string.Join("; ", low.Take(3).Select(r => $"{r.Code} · {r.Csat}★" + (string.IsNullOrEmpty(r.AgentName) ? "" : $" — {r.AgentName}"))), "#/reports"));
        if (cm.Overdue > 0)
            alerts.Add(Alert("warn", "inbox", $"{cm.Overdue} bình luận Fanpage quá hạn phản hồi", $"Chờ lâu nhất {Wait(cm.OldestSec ?? 0)}" + (cm.Unassigned > 0 ? $" · {cm.Unassigned} chưa giao" : ""), "#/posts?tab=queue"));
        else if (cm.Unassigned > 0)
            alerts.Add(Alert("warn", "inbox", $"{cm.Unassigned} bình luận Fanpage chưa giao nhân viên", "Vào Bình luận cần xử lý → Chia đều tự động", "#/posts?tab=queue"));
        var failed = await db.Messages.CountAsync(m => m.Direction == "out" && m.Status == "failed" && m.CreatedAt >= day);
        if (failed > 0) alerts.Add(Alert("warn", "send", $"{failed} tin nhắn gửi lỗi hôm nay", "Kiểm tra kết nối kênh / token", "#/channels"));
        var failedSurveys = await db.Surveys.CountAsync(s => s.SentAt >= day && s.SendStatus == "failed");
        if (failedSurveys > 0) alerts.Add(Alert("warn", "star", $"{failedSurveys} khảo sát gửi không thành công", "", "#/reports"));

        outp["presence"] = pres;
        outp["capacity"] = capacity;
        outp["load"] = load;
        outp["team"] = team;
        outp["live"] = new
        {
            open = await db.Conversations.CountAsync(x => x.Status == "open"), waiting = allOpen.Count, overdue = overdue.Count,
            at_risk = allOpen.Take(6).Select(x => ConvItem(x, now, names)).ToList(),
        };
        outp["alerts"] = alerts;
        return outp;
    }
}
