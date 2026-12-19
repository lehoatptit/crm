using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Omini.Shared.Data;
using Omini.Shared.Domain;
using Omini.Shared.Logging;
using Omini.Shared.Web;

namespace Omini.Telephony;

/// <summary>
/// /api/telesale/reports — báo cáo trung tâm gọi ra.
/// Chỉ số tổng hợp đọc từ sales.daily_stats (một dòng/ngày/chiến dịch/nhân viên); phân tích sâu (giờ, nguồn data, lần gọi, lịch hẹn)
/// đọc sales.attempts qua chỉ mục (day_vn, campaign_id) / (agent_id, day_vn).
/// </summary>
public static class TelesaleReports
{
    record Filter(DateOnly From, DateOnly To, int? CampaignId, List<int>? Agents, bool Self);

    static async Task<Filter> Parse(HttpContext ctx, AppDb db, User u)
    {
        var q = ctx.Request.Query;
        var today = Clock.VnToday;
        var to = DateOnly.TryParse(q["to"], CultureInfo.InvariantCulture, out var t) ? t : today;
        var from = DateOnly.TryParse(q["from"], CultureInfo.InvariantCulture, out var f) ? f : to.AddDays(-6);
        if (from > to) (from, to) = (to, from);
        if (to.DayNumber - from.DayNumber > 366) from = to.AddDays(-366);
        int? camp = int.TryParse(q["campaign_id"], out var c) ? c : null;
        List<int>? agents = null;
        if (!u.SeesAll()) agents = [u.Id];
        else if (int.TryParse(q["agent_id"], out var a)) agents = [a];
        else if (int.TryParse(q["team_id"], out var tm)) agents = await db.Users.AsNoTracking().Where(x => x.TeamId == tm).Select(x => x.Id).ToListAsync();
        return new Filter(from, to, camp, agents, !u.SeesAll());
    }

    static IQueryable<TsDailyStat> Stats(AppDb db, Filter f, DateOnly? from = null, DateOnly? to = null)
    {
        var a = from ?? f.From; var b = to ?? f.To;
        var q = db.TsDailyStats.AsNoTracking().Where(x => x.Day >= a && x.Day <= b);
        if (f.CampaignId is int c) q = q.Where(x => x.CampaignId == c);
        if (f.Agents is { } ag) q = q.Where(x => ag.Contains(x.AgentId));
        return q;
    }

    static IQueryable<TsAttempt> Attempts(AppDb db, Filter f)
    {
        var q = db.TsAttempts.AsNoTracking().Where(x => x.DayVn >= f.From && x.DayVn <= f.To);
        if (f.CampaignId is int c) q = q.Where(x => x.CampaignId == c);
        if (f.Agents is { } ag) q = q.Where(x => x.AgentId != null && ag.Contains(x.AgentId.Value));
        return q;
    }

    sealed class Agg
    {
        public int Attempts, Connected, FirstTouch, Noanswer, Busy, Wrong, Callback, Interested, Won, Rejected, Dnc, Days, Agents;
        public long TalkSec; public decimal Amount;
        public static Agg Of(IEnumerable<TsDailyStat> rows)
        {
            var g = new Agg();
            foreach (var r in rows)
            {
                g.Attempts += r.Attempts; g.Connected += r.Connected; g.FirstTouch += r.FirstTouch; g.Noanswer += r.Noanswer; g.Busy += r.Busy; g.Wrong += r.Wrong;
                g.Callback += r.Callback; g.Interested += r.Interested; g.Won += r.Won; g.Rejected += r.Rejected; g.Dnc += r.Dnc; g.TalkSec += r.TalkSec; g.Amount += r.Amount;
            }
            var list = rows as ICollection<TsDailyStat> ?? rows.ToList();
            g.Days = list.Select(r => r.Day).Distinct().Count();
            g.Agents = list.Where(r => r.AgentId > 0 && r.Attempts > 0).Select(r => r.AgentId).Distinct().Count();
            return g;
        }
        static double Pct(double a, double b) => b <= 0 ? 0 : Math.Round(100 * a / b, 1);
        public object Json() => new
        {
            attempts = Attempts, connected = Connected, contact_rate = Pct(Connected, Attempts), first_touch = FirstTouch,
            noanswer = Noanswer, busy = Busy, wrong = Wrong, wrong_rate = Pct(Wrong, Attempts), callback = Callback, interested = Interested,
            won = Won, rejected = Rejected, dnc = Dnc, conversion = Pct(Won, Connected), interest_rate = Pct(Interested + Won + Callback, Connected),
            talk_sec = TalkSec, aht = Connected == 0 ? 0 : (int)(TalkSec / Connected), amount = Amount, avg_deal = Won == 0 ? 0 : Math.Round(Amount / Won, 0),
            agents_active = Agents, calls_per_agent_day = Agents == 0 || Days == 0 ? 0 : Math.Round((double)Attempts / Agents / Days, 1),
        };
    }

    /// <summary>Thời gian sẵn sàng / bận của nhân viên trong kỳ (giây), cắt theo khung [from, to).</summary>
    static async Task<Dictionary<int, (long Online, long Busy)>> Presence(AppDb db, IEnumerable<int> ids, DateTime from, DateTime to)
    {
        var list = ids.ToList();
        var now = Clock.Now;
        var rows = await db.PresenceLogs.AsNoTracking().Where(p => list.Contains(p.UserId) && p.StartedAt < to && (p.EndedAt == null || p.EndedAt > from) && (p.Status == "online" || p.Status == "busy"))
            .Select(p => new { p.UserId, p.Status, p.StartedAt, p.EndedAt }).ToListAsync();
        var res = new Dictionary<int, (long, long)>();
        foreach (var r in rows)
        {
            var s = r.StartedAt < from ? from : r.StartedAt;
            var e = (r.EndedAt ?? now) > to ? to : (r.EndedAt ?? now);
            if (e <= s) continue;
            var sec = (long)(e - s).TotalSeconds;
            var cur = res.GetValueOrDefault(r.UserId);
            res[r.UserId] = r.Status == "online" ? (cur.Item1 + sec, cur.Item2) : (cur.Item1, cur.Item2 + sec);
        }
        return res;
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/telesale/reports");

        g.MapGet("", async (HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            var f = await Parse(ctx, db, u);
            var names = await db.UserNames();
            var camps = await db.TsCampaigns.AsNoTracking().Select(c => new { c.Id, c.Code, c.Name, c.Status, c.Members }).ToListAsync();
            if (f.Self) camps = camps.Where(c => ("," + (c.Members ?? "") + ",").Contains("," + u.Id + ",")).ToList();

            // ---------------------------------------------------------- tổng hợp từ daily_stats
            var rows = await Stats(db, f).ToListAsync();
            var days = f.To.DayNumber - f.From.DayNumber + 1;
            var prevRows = await Stats(db, f, f.From.AddDays(-days), f.From.AddDays(-1)).ToListAsync();
            var total = Agg.Of(rows);
            var attempts = Attempts(db, f);
            var unique = await attempts.Select(x => x.ContactId).Distinct().CountAsync();

            var trend = new JsonArray();
            for (var d = f.From; d <= f.To; d = d.AddDays(1))
            {
                var day = d;
                var dr = rows.Where(r => r.Day == day).ToList();
                trend.Add(J.Node(new { day = day.ToString("yyyy-MM-dd"), attempts = dr.Sum(r => r.Attempts), connected = dr.Sum(r => r.Connected), won = dr.Sum(r => r.Won), interested = dr.Sum(r => r.Interested), amount = dr.Sum(r => r.Amount) }));
            }

            // ---------------------------------------------------------- khung giờ × thứ (tỷ lệ bắt máy)
            var byHour = await attempts.GroupBy(x => new { x.DayVn, x.HourVn }).Select(x => new { x.Key.DayVn, x.Key.HourVn, N = x.Count(), C = x.Count(y => y.Connected), W = x.Count(y => y.Result == "won") }).ToListAsync();
            var heat = byHour.GroupBy(x => new { Dow = ((int)x.DayVn.DayOfWeek + 6) % 7, H = (int)x.HourVn })
                .Select(x => new { dow = x.Key.Dow, hour = x.Key.H, attempts = x.Sum(y => y.N), connected = x.Sum(y => y.C), won = x.Sum(y => y.W) }).ToList();

            // ---------------------------------------------------------- theo chiến dịch (+ ảnh chụp tình trạng data hiện tại)
            var campIds = rows.Select(r => r.CampaignId).Distinct().ToList();
            if (f.CampaignId is int fc && !campIds.Contains(fc)) campIds.Add(fc);
            if (f.CampaignId is null) campIds.AddRange(camps.Where(c => c.Status == "running" && !campIds.Contains(c.Id)).Select(c => c.Id));
            var now = Clock.Now;
            var snapQ = db.TsContacts.AsNoTracking().Where(x => campIds.Contains(x.CampaignId));
            if (f.Agents is { } fa) snapQ = snapQ.Where(x => x.AgentId != null && fa.Contains(x.AgentId.Value));
            var snap = await snapQ.GroupBy(x => x.CampaignId).Select(x => new
            {
                Id = x.Key, Total = x.Count(), Fresh = x.Count(y => y.State == "new"), Pending = x.Count(y => y.State == "retry" || y.State == "callback"),
                Done = x.Count(y => y.State == "done"), Dnc = x.Count(y => y.State == "dnc"), Overdue = x.Count(y => y.State == "callback" && y.NextCallAt < now),
            }).ToDictionaryAsync(x => x.Id);
            var campaigns = campIds.Distinct().Select(id =>
            {
                var c = camps.FirstOrDefault(x => x.Id == id);
                var a = Agg.Of(rows.Where(r => r.CampaignId == id).ToList());
                var s = snap.GetValueOrDefault(id);
                var tot = s?.Total ?? 0;
                return J.Merge(a.Json(), new
                {
                    campaign_id = id, code = c?.Code, name = c?.Name ?? $"#{id}", status = c?.Status,
                    data_total = tot, data_fresh = s?.Fresh ?? 0, data_pending = s?.Pending ?? 0, data_done = s?.Done ?? 0, data_dnc = s?.Dnc ?? 0, overdue_callbacks = s?.Overdue ?? 0,
                    penetration = tot == 0 ? 0 : Math.Round(100.0 * (tot - (s?.Fresh ?? 0)) / tot, 1),
                    exhaustion = tot == 0 ? 0 : Math.Round(100.0 * ((s?.Done ?? 0) + (s?.Dnc ?? 0)) / tot, 1),
                });
            }).OrderByDescending(x => x["attempts"]!.GetValue<int>()).ThenBy(x => x["name"]!.GetValue<string>()).ToList();

            // ---------------------------------------------------------- theo nhân viên
            var agentIds = rows.Where(r => r.AgentId > 0).Select(r => r.AgentId).Distinct().ToList();
            if (f.Agents is { } only) agentIds = agentIds.Union(only).Distinct().ToList();
            var fromUtc = f.From.ToDateTime(TimeOnly.MinValue) - Clock.Vn;
            var toUtc = f.To.AddDays(1).ToDateTime(TimeOnly.MinValue) - Clock.Vn;
            var pres = await Presence(db, agentIds, fromUtc, toUtc);
            var heldQ = db.TsContacts.AsNoTracking().Where(x => x.AgentId != null && agentIds.Contains(x.AgentId.Value));
            if (f.CampaignId is int hc) heldQ = heldQ.Where(x => x.CampaignId == hc);
            var held = await heldQ.GroupBy(x => x.AgentId!.Value).Select(x => new { Id = x.Key, Fresh = x.Count(y => y.State == "new"), Pending = x.Count(y => y.State == "retry" || y.State == "callback"), Overdue = x.Count(y => y.State == "callback" && y.NextCallAt < now) })
                .ToDictionaryAsync(x => x.Id);
            var agents = agentIds.Select(id =>
            {
                var a = Agg.Of(rows.Where(r => r.AgentId == id).ToList());
                var (on, busy) = pres.GetValueOrDefault(id);
                var h = held.GetValueOrDefault(id);
                return J.Merge(a.Json(), new
                {
                    agent_id = id, agent_name = names.Get(id) ?? $"#{id}", online_sec = on, busy_sec = busy,
                    utilization = on + busy == 0 ? 0 : Math.Round(100.0 * a.TalkSec / (on + busy), 1),
                    calls_per_hour = on + busy < 600 ? 0 : Math.Round(a.Attempts / ((on + busy) / 3600.0), 1),
                    held_fresh = h?.Fresh ?? 0, held_pending = h?.Pending ?? 0, overdue_callbacks = h?.Overdue ?? 0,
                });
            }).OrderByDescending(x => x["amount"]!.GetValue<decimal>()).ThenByDescending(x => x["won"]!.GetValue<int>()).ThenByDescending(x => x["attempts"]!.GetValue<int>()).ToList();

            // ---------------------------------------------------------- nguồn data (chất lượng danh sách)
            var sources = await attempts.Join(db.TsContacts, a => a.ContactId, c => c.Id, (a, c) => new { a.ContactId, a.Result, a.Connected, a.Amount, Source = c.Source ?? "" })
                .GroupBy(x => x.Source).Select(x => new
                {
                    source = x.Key, attempts = x.Count(), contacts = x.Select(y => y.ContactId).Distinct().Count(), connected = x.Count(y => y.Connected),
                    wrong = x.Count(y => y.Result == "wrong"), won = x.Count(y => y.Result == "won"), dnc = x.Count(y => y.Result == "dnc"),
                    interested = x.Count(y => y.Result == "interested" || y.Result == "callback"), amount = x.Sum(y => y.Amount ?? 0),
                }).OrderByDescending(x => x.attempts).Take(100).ToListAsync();

            // ---------------------------------------------------------- hiệu quả theo lần gọi
            var byAttempt = await attempts.GroupBy(x => x.AttemptNo > 6 ? 7 : x.AttemptNo)
                .Select(x => new { attempt_no = x.Key, attempts = x.Count(), connected = x.Count(y => y.Connected), won = x.Count(y => y.Result == "won") })
                .OrderBy(x => x.attempt_no).ToListAsync();

            // ---------------------------------------------------------- sản phẩm chốt
            var products = await attempts.Where(x => x.Result == "won").GroupBy(x => x.Product ?? "")
                .Select(x => new { product = x.Key, won = x.Count(), amount = x.Sum(y => y.Amount ?? 0) }).OrderByDescending(x => x.amount).ThenByDescending(x => x.won).Take(50).ToListAsync();

            // ---------------------------------------------------------- tuân thủ lịch hẹn (gọi lại đúng giờ ±15 phút)
            var cbQ = db.TsAttempts.AsNoTracking().Where(x => x.CallbackAt != null && x.CallbackAt >= fromUtc && x.CallbackAt < toUtc);
            if (f.CampaignId is int cc) cbQ = cbQ.Where(x => x.CampaignId == cc);
            if (f.Agents is { } ca) cbQ = cbQ.Where(x => x.AgentId != null && ca.Contains(x.AgentId.Value));
            var cbs = await cbQ.OrderBy(x => x.Id).Take(20000).Select(x => new { x.Id, x.ContactId, x.CallbackAt }).ToListAsync();
            var cIds = cbs.Select(x => x.ContactId).Distinct().ToList();
            var follow = await db.TsAttempts.AsNoTracking().Where(x => cIds.Contains(x.ContactId)).Select(x => new { x.Id, x.ContactId, x.CreatedAt }).ToListAsync();
            var byContact = follow.GroupBy(x => x.ContactId).ToDictionary(x => x.Key, x => x.OrderBy(y => y.Id).ToList());
            int onTime = 0, late = 0, missed = 0, upcoming = 0, early = 0;
            long lateSec = 0;
            var grace = TimeSpan.FromMinutes(15);
            foreach (var cb in cbs)
            {
                var next = byContact.GetValueOrDefault(cb.ContactId)?.FirstOrDefault(x => x.Id > cb.Id);
                if (next is null) { if (cb.CallbackAt > now) upcoming++; else missed++; continue; }
                if (next.CreatedAt < cb.CallbackAt!.Value - grace) early++;
                else if (next.CreatedAt <= cb.CallbackAt.Value + grace) onTime++;
                else { late++; lateSec += (long)(next.CreatedAt - cb.CallbackAt.Value).TotalSeconds; }
            }
            var due = onTime + late + missed + early;

            return Results.Json(new
            {
                range = new { from = f.From.ToString("yyyy-MM-dd"), to = f.To.ToString("yyyy-MM-dd"), days, prev_from = f.From.AddDays(-days).ToString("yyyy-MM-dd"), prev_to = f.From.AddDays(-1).ToString("yyyy-MM-dd") },
                scope = f.Self ? "self" : "all",
                overview = J.Merge(total.Json(), new { unique_contacts = unique }),
                prev = Agg.Of(prevRows).Json(),
                trend, heatmap = heat, campaigns, agents, sources, attempts_curve = byAttempt, products,
                callbacks = new
                {
                    set = cbs.Count, due, on_time = onTime, early, late, missed, upcoming,
                    on_time_rate = due == 0 ? 0 : Math.Round(100.0 * onTime / due, 1), avg_late_sec = late == 0 ? 0 : lateSec / late,
                },
                campaign_list = camps.OrderByDescending(c => c.Id).Select(c => new { c.Id, c.Code, c.Name, c.Status }),
            }, J.Opts);
        });

        // ============================================================ chi tiết cuộc gọi (call detail record)
        g.MapGet("/calls", async (HttpContext ctx, AppDb db, string? result, string? q, int? page, int? size) =>
        {
            var u = await ctx.CurrentUser(db);
            var f = await Parse(ctx, db, u);
            var (items, total) = await Cdr(db, f, result, q, Math.Max(page ?? 1, 1), Math.Clamp(size ?? 50, 1, 200));
            return Results.Json(new { items, total }, J.Opts);
        });

        // ============================================================ xuất CSV (Excel mở được tiếng Việt)
        g.MapGet("/export", async (HttpContext ctx, AppDb db, string kind, string? result, string? q) =>
        {
            var u = await ctx.CurrentUser(db);
            var f = await Parse(ctx, db, u);
            var sb = new StringBuilder("\uFEFF");
            static string E(object? v) { var s = Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""; return s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s; }
            void Line(params object?[] v) => sb.Append(string.Join(",", v.Select(E))).Append("\r\n");
            if (kind == "calls")
            {
                var (items, _) = await Cdr(db, f, result, q, 1, 200000);
                Line("Thời gian", "Mã chiến dịch", "Chiến dịch", "Nhân viên", "Mã KH", "Khách hàng", "Số điện thoại", "Lần gọi", "Kết quả", "Nghe máy", "Đàm thoại (giây)", "Hẹn gọi lại", "Sản phẩm", "Doanh số", "Ghi chú");
                foreach (var x in items.OfType<JsonObject>())
                    Line(x["at_vn"], x["campaign_code"], x["campaign_name"], x["agent_name"], x["external_id"], x["customer_name"], x["phone"], x["attempt_no"], x["result_label"],
                        x["connected"]!.GetValue<bool>() ? "Có" : "Không", x["talk_sec"], x["callback_vn"], x["product"], x["amount"], x["note"]);
            }
            else
            {
                // tái dùng báo cáo tổng hợp
                var rows = await Stats(db, f).ToListAsync();
                var names = await db.UserNames();
                var camps = await db.TsCampaigns.AsNoTracking().ToDictionaryAsync(c => c.Id, c => (c.Code, c.Name));
                Line(kind == "agents" ? "Nhân viên" : "Chiến dịch", "Cuộc gọi", "Nghe máy", "Tỷ lệ nghe máy %", "Gọi lần đầu", "Không nghe", "Máy bận", "Sai số", "Hẹn gọi lại", "Quan tâm", "Chốt đơn", "Tỷ lệ chốt %", "Từ chối", "Không gọi lại", "Đàm thoại (giây)", "AHT (giây)", "Doanh số");
                var groups = kind == "agents" ? rows.GroupBy(r => r.AgentId).Select(x => (names.Get(x.Key) ?? $"#{x.Key}", x.ToList()))
                    : rows.GroupBy(r => r.CampaignId).Select(x => (camps.TryGetValue(x.Key, out var c) ? $"{c.Code} {c.Name}" : $"#{x.Key}", x.ToList()));
                foreach (var (label, list) in groups)
                {
                    var a = Agg.Of(list);
                    Line(label, a.Attempts, a.Connected, a.Attempts == 0 ? 0 : Math.Round(100.0 * a.Connected / a.Attempts, 1), a.FirstTouch, a.Noanswer, a.Busy, a.Wrong, a.Callback, a.Interested, a.Won,
                        a.Connected == 0 ? 0 : Math.Round(100.0 * a.Won / a.Connected, 1), a.Rejected, a.Dnc, a.TalkSec, a.Connected == 0 ? 0 : a.TalkSec / a.Connected, a.Amount);
                }
            }
            OpsLog.Agent("telesale.report.export", u, kv: new { kind, from = f.From, to = f.To, campaign = f.CampaignId });
            var file = $"bao-cao-telesale-{kind}-{f.From:yyyyMMdd}-{f.To:yyyyMMdd}.csv";
            return Results.File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv; charset=utf-8", file);
        });
    }

    static async Task<(JsonArray Items, int Total)> Cdr(AppDb db, Filter f, string? result, string? q, int page, int size)
    {
        var query = Attempts(db, f);
        if (!string.IsNullOrEmpty(result)) query = result == "connected" ? query.Where(x => x.Connected) : query.Where(x => x.Result == result);
        var joined = query.Join(db.TsContacts, a => a.ContactId, c => c.Id, (a, c) => new { a, c });
        if (!string.IsNullOrWhiteSpace(q))
        {
            var like = $"%{q.Trim()}%";
            var tail = Omini.Conversations.OmniCore.PhoneTail(q);
            joined = joined.Where(x => EF.Functions.ILike(x.c.Name, like) || (x.c.ExternalId != null && EF.Functions.ILike(x.c.ExternalId, like)) || (tail.Length >= 3 && x.c.Phone.Contains(tail)));
        }
        var total = await joined.CountAsync();
        var rows = await joined.OrderByDescending(x => x.a.Id).Skip((page - 1) * size).Take(size)
            .Select(x => new { x.a.Id, x.a.CreatedAt, x.a.CampaignId, x.a.AgentId, x.a.Result, x.a.Connected, x.a.TalkSec, x.a.AttemptNo, x.a.CallbackAt, x.a.Product, x.a.Amount, x.a.Note, x.a.CallId, x.a.ContactId, x.c.Name, x.c.Phone, x.c.ExternalId })
            .ToListAsync();
        var names = await db.UserNames();
        var camps = await db.TsCampaigns.AsNoTracking().ToDictionaryAsync(c => c.Id, c => new { c.Code, c.Name });
        var labels = TelesaleApi.Outcomes.ToDictionary(o => o.Code, o => o.Label);
        var arr = new JsonArray();
        foreach (var x in rows)
        {
            var c = camps.GetValueOrDefault(x.CampaignId);
            arr.Add(J.Node(new
            {
                id = x.Id, created_at = J.Iso(x.CreatedAt), at_vn = (x.CreatedAt + Clock.Vn).ToString("dd/MM/yyyy HH:mm:ss"),
                campaign_id = x.CampaignId, campaign_code = c?.Code, campaign_name = c?.Name, agent_name = names.Get(x.AgentId),
                contact_id = x.ContactId, customer_name = x.Name, phone = x.Phone, external_id = x.ExternalId,
                result = x.Result, result_label = labels.GetValueOrDefault(x.Result, x.Result), connected = x.Connected, talk_sec = x.TalkSec, attempt_no = x.AttemptNo,
                callback_at = x.CallbackAt is { } cb ? J.Iso(cb) : null, callback_vn = x.CallbackAt is { } cv ? (cv + Clock.Vn).ToString("dd/MM/yyyy HH:mm") : null,
                product = x.Product, amount = x.Amount, note = x.Note, call_id = x.CallId,
            }));
        }
        return (arr, total);
    }
}
