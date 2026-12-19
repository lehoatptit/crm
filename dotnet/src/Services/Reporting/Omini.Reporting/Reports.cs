using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Omini.Shared.Data;
using Omini.Shared.Domain;
using Omini.Shared.Web;

namespace Omini.Reporting;

/// <summary>Một dòng báo cáo = một case (phiên hội thoại) + phiếu + khảo sát.</summary>
public sealed class Row
{
    public int SessionId; public string Code = ""; public int ConversationId; public string? Customer; public string? Contact;
    public string Channel = ""; public string ChannelLabel = ""; public int? AgentId; public string? AgentName;
    public DateTime OpenedAt; public string OpenedBy = ""; public DateTime? ClaimedAt; public DateTime? FirstResponseAt;
    public DateTime? ClosedAt; public string? CloseReason; public string? ClosedByName;
    public int? WaitSec; public int? FirstResponseSec; public int? HandleSec; public int MsgsIn; public int MsgsOut; public int Transfers;
    public CaseTicket? TicketEntity; public object? Ticket; public int? Csat; public string? CsatComment; public bool SurveySent; public string? SurveyStatus;
    public int Hour; public string Day = "";

    public Dictionary<string, object?> Dict() => new()
    {
        ["session_id"] = SessionId, ["code"] = Code, ["conversation_id"] = ConversationId, ["customer"] = Customer, ["contact"] = Contact,
        ["channel"] = Channel, ["channel_label"] = ChannelLabel, ["agent_id"] = AgentId, ["agent_name"] = AgentName,
        ["opened_at"] = OpenedAt, ["opened_by"] = OpenedBy, ["claimed_at"] = ClaimedAt, ["first_response_at"] = FirstResponseAt,
        ["closed_at"] = ClosedAt, ["close_reason"] = CloseReason, ["closed_by_name"] = ClosedByName,
        ["wait_sec"] = WaitSec, ["first_response_sec"] = FirstResponseSec, ["handle_sec"] = HandleSec,
        ["msgs_in"] = MsgsIn, ["msgs_out"] = MsgsOut, ["transfers"] = Transfers, ["ticket"] = Ticket, ["csat"] = Csat,
        ["csat_comment"] = CsatComment, ["survey_sent"] = SurveySent, ["survey_status"] = SurveyStatus, ["hour"] = Hour, ["day"] = Day,
    };
}

public record Filters(string? Channel = null, string? AgentId = null, string? DateFrom = null, string? DateTo = null, string? HourFrom = null,
    string? HourTo = null, string? Status = null, string? Result = null, string? Category = null, string? Csat = null, string? Q = null, string? Page = null);

/// <summary>Báo cáo case hỗ trợ + chỉ số KPI / chất lượng (reports.py).</summary>
public static class Reports
{
    public const int MaxRows = 50000;

    public static DateTime? Dt(string? v, bool end = false)
    {
        if (string.IsNullOrEmpty(v)) return null;
        DateTime d;
        if (v.Length <= 10)
        {
            if (!DateTime.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) throw ApiError.Bad($"Thời gian không hợp lệ: {v}");
            if (end) d = d.AddDays(1);
        }
        else if (!DateTime.TryParse(v[..Math.Min(16, v.Length)], CultureInfo.InvariantCulture, DateTimeStyles.None, out d))
            throw ApiError.Bad($"Thời gian không hợp lệ: {v}");
        return d - Clock.Vn;
    }

    static int? Hm(string? v)
    {
        if (string.IsNullOrEmpty(v)) return null;
        var p = v.Split(':');
        if (p.Length < 2 || !int.TryParse(p[0], out var h) || !int.TryParse(p[1], out var m)) throw ApiError.Bad($"Giờ không hợp lệ: {v}");
        return h * 60 + m;
    }

    public static int? Avg(IEnumerable<int?> xs)
    {
        var l = xs.Where(x => x is not null).Select(x => (double)x!.Value).ToList();
        return l.Count > 0 ? (int)Math.Round(l.Sum() / l.Count) : null;
    }

    public static double? Pct(int a, int b) => b != 0 ? Math.Round(100.0 * a / b, 1) : null;

    static int? P90(IEnumerable<int?> xs)
    {
        var l = xs.Where(x => x is not null).Select(x => x!.Value).OrderBy(x => x).ToList();
        return l.Count > 0 ? l[Math.Min(l.Count - 1, (int)(l.Count * 0.9))] : null;
    }

    public static async Task<List<Row>> Rows(AppDb db, User user, Filters f)
    {
        var q = from s in db.Sessions.AsNoTracking()
                join c in db.Conversations.AsNoTracking() on s.ConversationId equals c.Id
                join t0 in db.CaseTickets.AsNoTracking() on s.Id equals t0.SessionId into tj
                from t in tj.DefaultIfEmpty()
                join v0 in db.Surveys.AsNoTracking() on s.Id equals v0.SessionId into vj
                from v in vj.DefaultIfEmpty()
                select new { s, c.Name, c.Contact, ConvId = c.Id, t, v };
        var agent = user.SeesAll() ? f.AgentId : user.Id.ToString(); // nhân viên chỉ xem case của mình
        if (!string.IsNullOrEmpty(agent) && agent.All(char.IsDigit)) { var a = int.Parse(agent); q = q.Where(r => r.s.AgentId == a); }
        else if (agent == "none") q = q.Where(r => r.s.AgentId == null);
        if (!string.IsNullOrEmpty(f.Channel)) q = q.Where(r => r.s.Channel == f.Channel);
        if (!string.IsNullOrEmpty(f.Page) && f.Page != "all") { var pg = f.Page; q = q.Where(r => db.Conversations.Any(c => c.Id == r.ConvId && c.PageId == pg)); } // Page chỉ gắn với hội thoại Messenger
        if (Dt(f.DateFrom) is { } from) q = q.Where(r => r.s.OpenedAt >= from);
        if (Dt(f.DateTo, true) is { } to) q = q.Where(r => r.s.OpenedAt < to);
        if (f.Status == "open") q = q.Where(r => r.s.ClosedAt == null);
        else if (f.Status == "closed") q = q.Where(r => r.s.ClosedAt != null);
        if (!string.IsNullOrEmpty(f.Result)) q = q.Where(r => r.t != null && r.t.Result == f.Result);
        if (!string.IsNullOrEmpty(f.Category)) q = q.Where(r => r.t != null && r.t.Category == f.Category);
        var csat = f.Csat;
        if (csat == "answered") q = q.Where(r => r.v != null && r.v.Score != null);
        else if (csat == "unanswered") q = q.Where(r => r.v != null && r.v.Score == null);
        else if (csat == "low") q = q.Where(r => r.v != null && r.v.Score <= 2);
        else if (!string.IsNullOrEmpty(csat) && csat.All(char.IsDigit)) { var sc = int.Parse(csat); q = q.Where(r => r.v != null && r.v.Score == sc); }
        if (!string.IsNullOrEmpty(f.Q))
        {
            var t = f.Q.Trim();
            var like = $"%{t}%";
            q = q.Where(r => EF.Functions.ILike(r.s.Code, t) || (r.t != null && EF.Functions.ILike(r.t.Code!, t)) || EF.Functions.ILike(r.Name!, like)
                             || EF.Functions.ILike(r.Contact!, like) || (r.t != null && EF.Functions.ILike(r.t.Note!, like)));
        }
        var (h1, h2) = (Hm(f.HourFrom), Hm(f.HourTo));
        var names = await db.UserNames();
        var outp = new List<Row>();
        foreach (var r in await q.OrderByDescending(r => r.s.OpenedAt).Take(MaxRows).ToListAsync())
        {
            var s = r.s;
            var local = s.OpenedAt + Clock.Vn;
            var mins = local.Hour * 60 + local.Minute;
            if (h1 is int a1 && h2 is int a2)
            {
                var inside = a1 <= a2 ? a1 <= mins && mins < a2 : mins >= a1 || mins < a2; // 22:00–06:00 qua nửa đêm
                if (!inside) continue;
            }
            else if ((h1 is int b1 && mins < b1) || (h2 is int b2 && mins >= b2)) continue;
            outp.Add(new Row
            {
                SessionId = s.Id, Code = s.Code, ConversationId = r.ConvId, Customer = r.Name, Contact = r.Contact,
                Channel = s.Channel, ChannelLabel = Labels.Of(s.Channel), AgentId = s.AgentId, AgentName = names.Get(s.AgentId),
                OpenedAt = s.OpenedAt, OpenedBy = s.OpenedBy, ClaimedAt = s.ClaimedAt, FirstResponseAt = s.FirstResponseAt,
                ClosedAt = s.ClosedAt, CloseReason = s.CloseReason, ClosedByName = names.Get(s.ClosedById),
                WaitSec = Dicts.Sec(s.OpenedAt, s.ClaimedAt), FirstResponseSec = Dicts.Sec(s.OpenedAt, s.FirstResponseAt),
                HandleSec = Dicts.Sec(s.OpenedAt, s.ClosedAt), MsgsIn = s.MsgsIn, MsgsOut = s.MsgsOut, Transfers = s.Transfers,
                TicketEntity = r.t, Ticket = Dicts.Ticket(r.t, names), Csat = r.v?.Score, CsatComment = r.v?.Comment,
                SurveySent = r.v is not null, SurveyStatus = r.v?.SendStatus, Hour = local.Hour, Day = local.ToString("yyyy-MM-dd"),
            });
        }
        return outp;
    }

    public static Dictionary<string, object?> Kpi(List<Row> rows, int sla)
    {
        var closed = rows.Where(r => r.ClosedAt is not null).ToList();
        var tickets = rows.Where(r => r.TicketEntity is not null).ToList();
        var agentT = tickets.Where(r => r.TicketEntity!.Result != "auto").ToList();
        var answered = rows.Where(r => r.Csat is not null).ToList();
        var frt = rows.Select(r => r.FirstResponseSec).ToList();
        var responded = frt.Where(x => x is not null).Select(x => x!.Value).ToList();
        var resolved = agentT.Count(r => r.TicketEntity!.Result == "resolved");
        var sent = rows.Count(r => r.SurveySent);
        return new()
        {
            ["cases"] = rows.Count, ["closed"] = closed.Count, ["open"] = rows.Count - closed.Count,
            ["tickets"] = tickets.Count, ["auto_closed"] = tickets.Count - agentT.Count,
            ["resolved"] = resolved, ["resolution_rate"] = Pct(resolved, agentT.Count),
            ["follow_up"] = agentT.Count(r => r.TicketEntity!.Result is "follow_up" or "escalated" or "unresolved"),
            ["avg_wait_sec"] = Avg(rows.Select(r => r.WaitSec)), ["avg_first_response_sec"] = Avg(frt), ["p90_first_response_sec"] = P90(frt),
            ["avg_handle_sec"] = Avg(closed.Select(r => r.HandleSec)),
            ["sla_sec"] = sla != 0 ? sla : null,
            ["sla_met_rate"] = sla != 0 ? Pct(responded.Count(x => x <= sla), responded.Count) : null,
            ["no_response"] = closed.Count(r => r.FirstResponseSec is null && r.MsgsIn != 0),
            ["transfer_rate"] = Pct(rows.Count(r => r.Transfers != 0), rows.Count),
            ["msgs_in"] = rows.Sum(r => r.MsgsIn), ["msgs_out"] = rows.Sum(r => r.MsgsOut),
            ["surveys_sent"] = sent, ["surveys_answered"] = answered.Count,
            ["survey_response_rate"] = Pct(answered.Count, sent),
            ["csat_avg"] = answered.Count > 0 ? Math.Round((double)answered.Sum(r => r.Csat!.Value) / answered.Count, 2) : null,
            ["csat_rate"] = Pct(answered.Count(r => r.Csat >= 4), answered.Count),
            ["csat_dist"] = Enumerable.Range(1, 5).ToDictionary(i => i.ToString(), i => answered.Count(r => r.Csat == i)),
        };
    }

    /// <summary>Nhóm giữ thứ tự xuất hiện như dict.setdefault của Python.</summary>
    public static List<(TKey Key, List<Row> Rows)> Group<TKey>(IEnumerable<Row> rows, Func<Row, TKey> key)
    {
        var res = new List<(TKey, List<Row>)>();
        foreach (var r in rows)
        {
            var k = key(r);
            var i = res.FindIndex(x => EqualityComparer<TKey>.Default.Equals(x.Item1, k));
            if (i < 0) res.Add((k, [r])); else res[i].Item2.Add(r);
        }
        return res;
    }
}
