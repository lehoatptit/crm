using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Omini.Shared.Data;
using Omini.Shared.Domain;
using Omini.Shared.Logging;
using Omini.Shared.Web;

namespace Omini.Conversations;

/// <summary>
/// Lõi nghiệp vụ hội thoại đa kênh (dùng chung bởi omnichannel-service và channel-service):
/// phiên hỗ trợ · phân bổ (Digital ACD) · phiếu + khảo sát · kết nối kênh · nhận tin.
/// Chuyển nguyên văn từ sessions.py / routing.py / cases.py / channels.py / fbposts.py.
/// </summary>
public partial class OmniCore(AppDb db, IHttpClientFactory http, ILogger<OmniCore> log, Poke poke, Omini.Shared.Ai.AiClient ai)
{
    public AppDb Db => db;
    public Poke Poke => poke;
    public Omini.Shared.Ai.AiClient Ai => ai;
    static readonly DateTime Far = new(9999, 1, 1);

    // ==================================================================== phiên hội thoại (sessions.py)
    public async Task<ConversationSession?> CurrentSession(Conversation conv)
    {
        if (conv.SessionId is not int sid) return null;
        var s = await db.Sessions.FindAsync(sid);
        return s is { ClosedAt: null } ? s : null;
    }

    public async Task<ConversationSession> OpenSession(Conversation conv, string by, string reason, User? user = null)
    {
        await db.SaveChangesAsync();
        var seq = (await db.Sessions.Where(x => x.ConversationId == conv.Id).MaxAsync(x => (int?)x.Seq) ?? 0) + 1;
        var s = new ConversationSession
        {
            ConversationId = conv.Id, Seq = seq, Code = $"C{conv.Id}-S{seq}", Channel = conv.Channel, OpenedAt = Clock.Now, OpenedBy = by,
            AgentId = conv.OwnerId, ClaimedAt = conv.OwnerId is not null ? Clock.Now : null,
        };
        db.Sessions.Add(s);
        await db.SaveChangesAsync();
        conv.SessionId = s.Id;
        OpsLog.Event("session.open", conv, s, user, kv: new { by, reason, seq, owner = conv.OwnerId });
        return s;
    }

    public async Task<ConversationSession> EnsureSession(Conversation conv, string by, string reason, User? user = null) =>
        await CurrentSession(conv) ?? await OpenSession(conv, by, reason, user);

    public async Task SessionOnAssign(Conversation conv, User? agent, string how, User? actor = null)
    {
        var s = await CurrentSession(conv);
        if (s is null || agent is null) return;
        if (s.AgentId is not null && s.AgentId != agent.Id) s.Transfers += 1;
        s.AgentId = agent.Id;
        s.ClaimedAt ??= Clock.Now;
    }

    public async Task<ConversationSession> SessionOnMessage(Conversation conv, string direction, User? user = null)
    {
        var s = await CurrentSession(conv) ?? await OpenSession(conv, direction == "out" ? "agent" : "customer",
            direction == "out" ? "agent_message" : "customer_message", user);
        if (direction == "in") s.MsgsIn += 1;
        else if (direction == "out")
        {
            s.MsgsOut += 1;
            if (user is not null) s.FirstResponseAt ??= Clock.Now;
        }
        return s;
    }

    public async Task CloseSession(Conversation conv, User? user, string reason)
    {
        var s = await CurrentSession(conv);
        if (s is null) return;
        var now = Clock.Now;
        s.ClosedAt = now; s.ClosedById = user?.Id; s.CloseReason = reason;
        var agent = s.AgentId is int a ? await db.Users.FindAsync(a) : null;
        OpsLog.Event("session.close", conv, s, user, kv: new
        {
            reason, handled_by = agent?.Email, duration_sec = (int)(now - s.OpenedAt).TotalSeconds,
            wait_to_claim_sec = s.ClaimedAt is { } c ? (int)(c - s.OpenedAt).TotalSeconds : (int?)null,
            first_response_sec = s.FirstResponseAt is { } f ? (int)(f - s.OpenedAt).TotalSeconds : (int?)null,
            msgs_in = s.MsgsIn, msgs_out = s.MsgsOut, transfers = s.Transfers,
        });
    }

    // ==================================================================== phân bổ (routing.py)
    public Task<Dictionary<string, string?>> Cfg() => RoutingCfg.Load(db);

    public static string Norm(string? s)
    {
        var d = (s ?? "").ToLowerInvariant().Replace("đ", "d").Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var ch in d) if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        return sb.ToString();
    }

    static bool Whole(string needle, string hay) => Regex.IsMatch(hay, @"(?<!\w)" + Regex.Escape(needle) + @"(?!\w)");

    /// <summary>Khớp nguyên từ, phân biệt dấu ("hỏng" ≠ "không") trừ khi khách gõ không dấu hoặc từ khóa không dấu.</summary>
    public static bool KwMatch(string keyword, string? text)
    {
        var k = keyword.ToLowerInvariant().Trim();
        var t = (text ?? "").ToLowerInvariant();
        if (k == "") return false;
        if (Whole(k, t)) return true;
        if (Norm(t) == t.Replace("đ", "d") || Norm(k) == k.Replace("đ", "d")) return Whole(Norm(k), Norm(t));
        return false;
    }

    public static HashSet<string> SkillsOf(User u) =>
        (u.Skills ?? "").Split(',').Where(x => x.Trim() != "").Select(x => Norm(x).Trim()).ToHashSet();

    public void SysNote(Conversation conv, string text) =>
        db.Messages.Add(new Message { ConversationId = conv.Id, Direction = "sys", Text = text, SessionId = conv.SessionId, CreatedAt = Clock.Now });

    public static readonly Dictionary<string, string> PresenceLabel = new() { ["online"] = "Sẵn sàng", ["busy"] = "Bận", ["offline"] = "Ngoại tuyến" };

    /// <summary>Đổi trạng thái nhân viên, lưu lịch sử (presence_logs) và ghi agents.log.</summary>
    public async Task<bool> SetPresence(User user, string status, string? reason = null, string source = "user")
    {
        reason = status == "busy" ? reason?.Trim().Trunc(120).NullIfEmpty() : null;
        if (user.Presence == status && (user.PresenceReason.NullIfEmpty()) == reason && user.PresenceSince is not null) return false;
        var now = Clock.Now;
        var (prev, prevReason, since) = (user.Presence, user.PresenceReason, user.PresenceSince);
        foreach (var row in await db.PresenceLogs.Where(p => p.UserId == user.Id && p.EndedAt == null).ToListAsync()) row.EndedAt = now;
        db.PresenceLogs.Add(new PresenceLog { UserId = user.Id, Status = status, Reason = reason, StartedAt = now, Source = source });
        user.Presence = status; user.PresenceReason = reason; user.PresenceSince = now;
        OpsLog.Agent("agent.status", user, kv: new Dictionary<string, object?>
        {
            ["from"] = prev, ["to"] = status, ["reason"] = reason, ["prev_reason"] = prevReason, ["source"] = source,
            ["prev_duration_sec"] = since is { } s ? (int)(now - s).TotalSeconds : null,
        });
        return true;
    }

    /// <summary>Số tương tác đang mở của mỗi nhân viên (mức sử dụng năng lực).</summary>
    public async Task<Dictionary<int, int>> Load() =>
        await db.Conversations.Where(c => c.Status == "open" && c.OwnerId != null).GroupBy(c => c.OwnerId!.Value)
            .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);

    public static void SetSla(Conversation conv, IReadOnlyDictionary<string, string?> c)
    {
        if (conv.WaitingSince is { } w)
        {
            var vip = RoutingCfg.Int(c, "sla_vip_minutes");
            var mins = conv.Vip && vip != 0 ? vip : RoutingCfg.Int(c, "sla_minutes");
            conv.SlaDueAt = mins != 0 ? w.AddMinutes(mins) : null;
        }
        else conv.SlaDueAt = null;
    }

    public static (int, DateTime, DateTime) QueueKey(Conversation conv, IReadOnlyDictionary<string, string?> c, DateTime now)
    {
        var eff = conv.Priority;
        if (conv.Vip && c.Get("routing_vip") == "1") eff += 2;
        if (conv.SlaDueAt is { } d && d <= now.AddMinutes(2)) eff += 1; // sắp quá SLA
        return (-eff, conv.SlaDueAt ?? Far, conv.WaitingSince ?? conv.CreatedAt);
    }

    public static List<Conversation> SortQueue(IEnumerable<Conversation> q, IReadOnlyDictionary<string, string?> c, DateTime now) =>
        q.OrderBy(x => QueueKey(x, c, now)).ToList();

    public async Task<RoutingRule?> ApplyRules(Conversation conv, string? text)
    {
        foreach (var r in await db.RoutingRules.Where(r => r.Active).OrderBy(r => r.Position).ThenBy(r => r.Id).ToListAsync())
        {
            if (!string.IsNullOrEmpty(r.Channel) && r.Channel != conv.Channel) continue;
            if (r.VipOnly && !conv.Vip) continue;
            var kws = (r.Keywords ?? "").Split(',').Where(k => k.Trim() != "").ToList();
            if (kws.Count > 0 && !kws.Any(k => KwMatch(k, text))) continue;
            if (r.TeamId is not null) conv.TeamId = r.TeamId;
            if (!string.IsNullOrEmpty(r.Skill)) conv.Skill = r.Skill.Trim();
            if (r.Priority is int p) conv.Priority = Math.Max(conv.Priority, p);
            SysNote(conv, $"Áp dụng quy tắc phân bổ “{r.Name}”");
            return r;
        }
        return null;
    }

    /// <summary>Chọn nhân viên phù hợp nhất (nhóm + tràn nhóm, kỹ năng, năng lực, chiến lược, ưu tiên người cũ).</summary>
    public async Task<User?> PickAgent(Conversation? conv = null, int? teamId = null, string? skill = null, int? exclude = null,
        int? prefer = null, bool capacity = true, IReadOnlyDictionary<string, string?>? c = null, bool excludeSet = false, bool preferSet = false)
    {
        c ??= await Cfg();
        if (conv is not null)
        {
            teamId ??= conv.TeamId;
            skill ??= conv.Skill;
            if (!excludeSet) exclude ??= conv.SkipAgentId;
            if (!preferSet) prefer ??= conv.LastOwnerId;
        }
        var everyone = await db.Users.Where(u => u.Active && u.AcceptChats).ToListAsync();
        var agents = everyone;
        if (c.Get("routing_require_online") == "1") agents = agents.Where(u => u.Presence == "online").ToList();
        if (exclude is int ex && ex != 0) agents = agents.Where(u => u.Id != ex).ToList();
        var used = await Load();
        if (capacity) agents = agents.Where(u => used.GetValueOrDefault(u.Id) < (u.MaxChats == 0 ? 5 : u.MaxChats)).ToList();
        var want = !string.IsNullOrEmpty(skill) && c.Get("routing_skills") == "1" ? Norm(skill).Trim() : "";
        if (want != "" && !everyone.Any(u => SkillsOf(u).Contains(want))) want = ""; // không ai có kỹ năng này: đừng chặn mãi
        var tid = teamId;
        var tried = new HashSet<int>();
        List<User> cand;
        while (true)
        {
            cand = agents.Where(u => tid is null || u.TeamId == tid).ToList();
            if (want != "" && tried.Count == 0) cand = cand.Where(u => SkillsOf(u).Contains(want)).ToList();
            if (cand.Count > 0) break;
            if (tid is not int t) return null;
            var team = await db.Teams.FindAsync(t);
            tried.Add(t);
            var nxt = team?.OverflowTeamId;
            if (team is { OverflowMinutes: > 0 } && conv?.WaitingSince is { } ws && Clock.Now - ws < TimeSpan.FromMinutes(team.OverflowMinutes))
                return null; // chờ nhóm chính thêm một chút
            if (nxt is null || tried.Contains(nxt.Value)) return null;
            tid = nxt;
        }
        if (prefer is int pf && pf != 0 && c.Get("routing_last_agent") == "1")
            if (cand.FirstOrDefault(u => u.Id == pf) is { } p) return p;
        var old = DateTime.MinValue;
        return c.Get("routing_strategy") switch
        {
            "round_robin" => cand.OrderBy(u => u.LastAssignedAt ?? old).ThenBy(u => u.Id).First(),
            "longest_idle" => cand.OrderBy(u => Max(u.LastAssignedAt ?? old, u.LastReplyAt ?? old)).ThenBy(u => u.Id).First(),
            _ => cand.OrderBy(u => used.GetValueOrDefault(u.Id)).ThenBy(u => u.LastAssignedAt ?? old).ThenBy(u => u.Id).First(),
        };
    }

    static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    /// <summary>Nhận một tương tác trong hàng chờ một cách nguyên tử (an toàn với nhiều tiến trình). how: auto | claim | auto_reassign</summary>
    public async Task<bool> Assign(Conversation conv, User agent, string note, string how = "auto")
    {
        await db.SaveChangesAsync();
        var now = Clock.Now;
        var n = await db.Conversations.Where(c => c.Id == conv.Id && c.OwnerId == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.OwnerId, agent.Id).SetProperty(c => c.AssignedAt, now));
        await db.Entry(conv).ReloadAsync();
        if (n == 0) return false;
        agent.LastAssignedAt = now;
        SysNote(conv, note);
        await SessionOnAssign(conv, agent, how);
        OpsLog.Event(how == "claim" ? "conv.claim" : "conv.assign", conv, await CurrentSession(conv), agent, kv: new { how, note });
        return true;
    }

    /// <summary>Phân công / chuyển thủ công.</summary>
    public async Task SetOwner(Conversation conv, int? userId, User actor)
    {
        if (conv.OwnerId == userId) return;
        var old = conv.OwnerId;
        if (old is not null) conv.LastOwnerId = old;
        conv.OwnerId = userId;
        conv.AssignedAt = userId is not null ? Clock.Now : null;
        conv.SkipAgentId = null;
        var oldU = old is int o ? await db.Users.FindAsync(o) : null;
        if (userId is int uid)
        {
            var u = await db.Users.FindAsync(uid);
            if (u is not null) u.LastAssignedAt = Clock.Now;
            SysNote(conv, $"{actor.Name} " + (uid == actor.Id ? "đã nhận xử lý" : $"phân công cho {u?.Name ?? "?"}"));
            var how = uid == actor.Id ? "takeover" : "transfer";
            await SessionOnAssign(conv, u, how, actor);
            OpsLog.Event("conv.transfer", conv, await CurrentSession(conv), actor, kv: new { how, from_agent = oldU?.Email, to_agent = (object?)u?.Email ?? uid });
        }
        else
        {
            SysNote(conv, $"{actor.Name} đưa tương tác về hàng đợi");
            OpsLog.Event("conv.requeue", conv, await CurrentSession(conv), actor, kv: new { from_agent = oldU?.Email, reason = "manual" });
        }
    }

    public async Task Requeue(Conversation conv, string note, int? skip = null)
    {
        var old = conv.OwnerId is int o ? await db.Users.FindAsync(o) : null;
        OpsLog.Event("conv.requeue", conv, await CurrentSession(conv), kv: new { from_agent = old?.Email, reason = note });
        if (conv.OwnerId is not null) conv.LastOwnerId = conv.OwnerId;
        conv.OwnerId = null; conv.AssignedAt = null; conv.SkipAgentId = skip;
        SysNote(conv, note);
    }

    /// <summary>Sau khi lưu tin của khách. Trả về nội dung tự trả lời (ngoài giờ) nếu có.</summary>
    public async Task<string?> OnInbound(Conversation conv, string? text, DateTime when, bool isNew)
    {
        var c = await Cfg();
        if (conv.CustomerId is int cid && !conv.Vip)
        {
            var cu = await db.Customers.FindAsync(cid);
            conv.Vip = cu is { Vip: true };
        }
        if (conv.Status == "closed")
        {
            conv.Status = "open";
            await OpenSession(conv, "customer", "customer_returned");
            SysNote(conv, "Khách nhắn lại — mở lại tương tác");
            if (conv.OwnerId is not null && RoutingCfg.ClaimMode(c)) await Requeue(conv, "Chờ nhân viên tiếp nhận");
            else if (conv.OwnerId is not null && c.Get("routing_enabled") == "1") await Requeue(conv, "Đưa vào hàng đợi (ưu tiên nhân viên đã hỗ trợ trước đó)");
        }
        else await EnsureSession(conv, "customer", isNew ? "new" : "customer_message");
        conv.WaitingSince ??= when;
        SetSla(conv, c);
        if (isNew || (conv.TeamId is null && string.IsNullOrEmpty(conv.Skill))) await ApplyRules(conv, text);
        string? reply = null;
        if (!RoutingCfg.InBusinessHours(c))
        {
            var last = conv.AfterHoursRepliedAt;
            if (!string.IsNullOrEmpty(c.Get("bh_message")) && (last is null || Clock.Now - last > TimeSpan.FromHours(12)))
            {
                conv.AfterHoursRepliedAt = Clock.Now;
                reply = c.Get("bh_message");
            }
        }
        if (conv.OwnerId is null && RoutingCfg.MayDispatch(c))
        {
            var agent = await PickAgent(conv, c: c);
            if (agent is not null)
            {
                var why = agent.Id == conv.LastOwnerId && c.Get("routing_last_agent") == "1"
                    ? "nhân viên đã hỗ trợ trước đó" : RoutingCfg.Strategies.GetValueOrDefault(c.Get("routing_strategy") ?? "", "");
                await Assign(conv, agent, $"Tự động phân bổ cho {agent.Name} ({why.ToLowerInvariant()})");
            }
        }
        return reply;
    }

    public async Task OnAgentReply(Conversation conv, User user)
    {
        var now = Clock.Now;
        conv.WaitingSince = null; conv.SlaDueAt = null;
        conv.FirstResponseAt ??= now;
        conv.SkipAgentId = null;
        user.LastReplyAt = now;
        if (conv.Status == "closed")
        {
            conv.Status = "open";
            await OpenSession(conv, "agent", "agent_reply", user);
        }
        if (conv.OwnerId is null)
        {
            conv.OwnerId = user.Id; conv.AssignedAt = now;
            user.LastAssignedAt = now;
            await SessionOnAssign(conv, user, "reply");
        }
    }

    public async Task CloseConv(Conversation conv, User user)
    {
        conv.Status = "closed";
        conv.WaitingSince = null; conv.SlaDueAt = null;
        if (conv.OwnerId is not null) conv.LastOwnerId = conv.OwnerId;
        SysNote(conv, $"{user.Name} đã đóng tương tác");
        await CloseSession(conv, user, "agent");
    }

    public async Task<int> Dispatch(IReadOnlyDictionary<string, string?>? c = null)
    {
        c ??= await Cfg();
        if (!RoutingCfg.MayDispatch(c)) return 0;
        var now = Clock.Now;
        var queue = SortQueue(await db.Conversations.Where(x => x.Status == "open" && x.OwnerId == null).ToListAsync(), c, now);
        var n = 0;
        foreach (var conv in queue)
        {
            var agent = await PickAgent(conv, c: c);
            if (agent is not null && await Assign(conv, agent, $"Tự động phân bổ từ hàng đợi cho {agent.Name}"))
            {
                n++;
                await db.SaveChangesAsync();
            }
        }
        return n;
    }

    /// <summary>Việc định kỳ (chỉ MỘT tiến trình chạy — khóa advisory PostgreSQL).</summary>
    public async Task<Dictionary<string, int>> Tick()
    {
        var c = await Cfg();
        var now = Clock.Now;
        var outp = new Dictionary<string, int> { ["offline"] = 0, ["reassigned"] = 0, ["closed"] = 0, ["dispatched"] = 0 };
        var claim = RoutingCfg.ClaimMode(c);
        // 1. hết hạn tín hiệu trực tuyến
        var timeout = RoutingCfg.Int(c, "presence_timeout");
        var limit = now.AddMinutes(-(timeout == 0 ? 3 : timeout));
        foreach (var u in await db.Users.Where(u => u.Presence != "offline" && (u.PresenceAt == null || u.PresenceAt < limit)).ToListAsync())
        {
            await SetPresence(u, "offline", source: "timeout");
            outp["offline"]++;
            if (c.Get("reassign_offline") == "1" && (c.Get("routing_enabled") == "1" || claim))
                foreach (var conv in await db.Conversations.Where(x => x.OwnerId == u.Id && x.Status == "open" && x.WaitingSince != null).ToListAsync())
                {
                    await Requeue(conv, $"{u.Name} đã ngoại tuyến — đưa về hàng đợi", u.Id);
                    outp["reassigned"]++;
                }
        }
        await db.SaveChangesAsync();
        // 2. tự chuyển khi nhân viên không phản hồi kịp
        var mins = RoutingCfg.Int(c, "reassign_minutes");
        if (mins != 0 && (c.Get("routing_enabled") == "1" || claim))
        {
            foreach (var conv in await db.Conversations.Where(x => x.Status == "open" && x.OwnerId != null && x.WaitingSince != null).ToListAsync())
            {
                var w = conv.WaitingSince!.Value;
                var since = Max(w, conv.AssignedAt ?? w);
                if (now - since < TimeSpan.FromMinutes(mins)) continue;
                if (claim)
                {
                    var old = await db.Users.FindAsync(conv.OwnerId!.Value);
                    await Requeue(conv, $"{old?.Name ?? "?"} quá {mins} phút chưa phản hồi — đưa về chờ tiếp nhận", conv.OwnerId);
                    outp["reassigned"]++;
                    continue;
                }
                var agent = await PickAgent(conv, exclude: conv.OwnerId, prefer: 0, c: c, excludeSet: true, preferSet: true);
                if (agent is not null)
                {
                    var old = await db.Users.FindAsync(conv.OwnerId!.Value);
                    conv.LastOwnerId = conv.OwnerId; conv.OwnerId = null;
                    await Assign(conv, agent, $"Tự động chuyển từ {old?.Name ?? "?"} sang {agent.Name} do quá {mins} phút chưa phản hồi", "auto_reassign");
                    outp["reassigned"]++;
                }
            }
        }
        // 3. tự đóng tương tác không hoạt động
        var hours = RoutingCfg.Int(c, "auto_close_hours");
        var toSurvey = new List<(int, int)>();
        if (hours != 0)
        {
            var cutoff = now.AddHours(-hours);
            foreach (var conv in await db.Conversations.Where(x => x.Status == "open" && x.WaitingSince == null && x.LastMessageAt < cutoff).ToListAsync())
            {
                conv.Status = "closed";
                if (conv.OwnerId is not null) conv.LastOwnerId = conv.OwnerId;
                SysNote(conv, $"Tự động đóng sau {hours} giờ không có tương tác");
                var sess = await AutoCloseTicket(conv, hours);
                await CloseSession(conv, null, "auto_idle");
                if (sess is not null && c.Get("survey_on_auto_close") == "1" && c.Get("survey_enabled") == "1") toSurvey.Add((conv.Id, sess.Id));
                outp["closed"]++;
            }
        }
        await db.SaveChangesAsync();
        outp["dispatched"] = await Dispatch(c);
        await db.SaveChangesAsync();
        foreach (var (cid, sid) in toSurvey)
        {
            try
            {
                var conv = await db.Conversations.FindAsync(cid);
                var sess = await db.Sessions.FindAsync(sid);
                if (conv is not null && sess is not null) await SendSurveyMsg(conv, sess, null);
            }
            catch (Exception e) { log.LogError(e, "survey after auto close failed"); }
        }
        return outp;
    }

    public async Task<Dictionary<string, object?>> Stats()
    {
        var now = Clock.Now;
        var c = await Cfg();
        var open = db.Conversations.Where(x => x.Status == "open");
        var today = Clock.VnMidnightUtc();
        var firsts = await db.Conversations.Where(x => x.FirstResponseAt != null && x.FirstResponseAt >= today)
            .Select(x => new { x.CreatedAt, x.FirstResponseAt }).ToListAsync();
        var secs = firsts.Where(f => f.FirstResponseAt >= f.CreatedAt).Select(f => (f.FirstResponseAt!.Value - f.CreatedAt).TotalSeconds).ToList();
        double? avg = firsts.Count > 0 ? secs.Sum() / firsts.Count : null;
        return new()
        {
            ["queued"] = await open.CountAsync(x => x.OwnerId == null),
            ["open"] = await open.CountAsync(),
            ["waiting"] = await open.CountAsync(x => x.WaitingSince != null),
            ["overdue"] = await open.CountAsync(x => x.SlaDueAt != null && x.SlaDueAt < now),
            ["avg_first_response_sec"] = avg is double a ? (int)Math.Round(a, MidpointRounding.ToEven) : null,
            ["in_business_hours"] = RoutingCfg.InBusinessHours(c),
            ["routing_enabled"] = c.Get("routing_enabled") == "1",
            ["claim_mode"] = RoutingCfg.ClaimMode(c),
        };
    }
}
