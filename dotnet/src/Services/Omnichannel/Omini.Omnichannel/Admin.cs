using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Omini.Conversations;
using Omini.Shared.Data;
using Omini.Shared.Domain;
using Omini.Shared.Logging;
using Omini.Shared.Web;

namespace Omini.Omnichannel;

public record PresenceIn(string? Status, string? Reason, string? Source);
public record SetPresenceIn(string? Status, string? Reason);
public record AgentIn(int? TeamId, string? Skills, int MaxChats = 5, bool AcceptChats = true);
public record RuleIn(string? Name, int Position = 0, bool Active = true, string? Channel = null, string? Keywords = null, bool VipOnly = false,
    int? TeamId = null, string? Skill = null, int? Priority = null);
public record QuickIn(string? Shortcut, string? Title, string? Content, bool Shared = true);
public record InternalIn(string? Room, string? Text, int? ConversationId, List<int>? UploadIds = null, string? Sticker = null);
public record ComposeIn(string? To, string? Name, string? Subject, string? Text, int? CustomerId, int? LeadId);

/// <summary>Trạng thái nhân viên, giám sát, cấu hình phân bổ, mẫu trả lời nhanh, chat nội bộ, lịch sử tương tác, soạn email, cài đặt kênh.</summary>
public static class AdminApi
{
    static string Hex(int bytes) => Convert.ToHexString(RandomNumberGenerator.GetBytes(bytes)).ToLowerInvariant();

    static async Task ApplyPresence(AppDb db, OmniCore core, User user, string status, string? reason, string source)
    {
        var before = user.Presence;
        if (!await core.SetPresence(user, status, reason, source) && source is "logout" or "supervisor")
        {
            var last = await db.PresenceLogs.Where(p => p.UserId == user.Id).OrderByDescending(p => p.Id).FirstOrDefaultAsync();
            if (last is not null) last.Source = source; // trạng thái không đổi: ghi nhận ai đặt gần nhất
        }
        if (status == "offline" && before != "offline")
        {
            if (source == "logout") OpsLog.Agent("agent.logout", user);
            var c = await RoutingCfg.Load(db);
            if (c.Get("reassign_offline") == "1" && (c.Get("routing_enabled") == "1" || RoutingCfg.ClaimMode(c)))
                foreach (var conv in await db.Conversations.Where(x => x.OwnerId == user.Id && x.Status == "open" && x.WaitingSince != null).ToListAsync())
                    await core.Requeue(conv, $"{user.Name} chuyển sang ngoại tuyến — đưa về hàng đợi", user.Id);
        }
        await db.SaveChangesAsync();
        if (status == "online" && before != "online")
        {
            await core.Dispatch();
            await db.SaveChangesAsync();
        }
        core.Poke.Send("presence");
    }

    static DateTime ParseDay(string v) =>
        DateTime.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d - Clock.Vn : throw ApiError.Bad("Ngày không hợp lệ");

    public static void Map(RouteGroupBuilder api)
    {
        // ============================================================ presence
        api.MapPost("/me/presence", async (PresenceIn data, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var user = await ctx.CurrentUser(db);
            V.Pattern(data.Status, "status", "^(online|busy|away|offline)$");
            V.Opt(data.Reason, "reason", 120);
            V.Pattern(data.Source, "source", "^(user|logout)$");
            user.PresenceAt = Clock.Now;
            if (!string.IsNullOrEmpty(data.Status))
            {
                var status = data.Status == "away" ? "busy" : data.Status;
                if (status == "busy" && string.IsNullOrWhiteSpace(data.Reason)) throw ApiError.Bad("Hãy chọn hoặc nhập lý do bận");
                await ApplyPresence(db, core, user, status, data.Reason, data.Source.NullIfEmpty() ?? "user");
            }
            else
            {
                var last = await db.PresenceLogs.Where(p => p.UserId == user.Id).OrderByDescending(p => p.Id).FirstOrDefaultAsync();
                if (user.Presence == "offline" && !(last is { Source: "user" or "supervisor", Status: "offline" }))
                    await ApplyPresence(db, core, user, "online", null, "auto"); // mở tab CRM = sẵn sàng
                else if (user.PresenceSince is null)
                    await core.SetPresence(user, user.Presence.NullIfEmpty() ?? "online", user.PresenceReason, "auto");
                await db.SaveChangesAsync();
            }
            return new { presence = user.Presence, reason = user.PresenceReason, since = user.PresenceSince, busy_reasons = Labels.BusyReasons };
        });

        // ============================================================ supervisor monitor
        api.MapGet("/monitor/agents", async (HttpContext ctx, AppDb db, string? page) =>
        {
            var user = await ctx.CurrentUser(db);
            user.RequireLead();
            var (now, day) = (Clock.Now, Clock.VnMidnightUtc());
            var users = await db.Users.AsNoTracking().Where(u => u.Active).OrderBy(u => u.Name).ToListAsync();
            var teams = await db.TeamNames();
            var openBy = await db.Conversations.Where(c => c.Status == "open" && c.OwnerId != null).GroupBy(c => c.OwnerId!.Value)
                .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            var waitBy = await db.Conversations.Where(c => c.Status == "open" && c.OwnerId != null && c.WaitingSince != null).GroupBy(c => c.OwnerId!.Value)
                .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            var outBy = await ChannelStats.MsgOut(db, day);
            var callBy = await ChannelStats.Calls(db, day);
            var cm = await CommentStats.Compute(db, day, day.AddDays(1), RoutingCfg.Int(await RoutingCfg.Load(db), "sla_minutes") * 60, null, page == "all" ? null : page);
            var sessBy = await SessionStats.Today(db, day, RoutingCfg.Int(await RoutingCfg.Load(db), "sla_minutes") * 60);
            var logs = await db.PresenceLogs.AsNoTracking().Where(p => p.EndedAt == null || p.EndedAt >= day).ToListAsync();
            var agents = new List<object>();
            foreach (var u in users)
            {
                var t = new Dictionary<string, double> { ["online"] = 0, ["busy"] = 0, ["offline"] = 0 };
                var reasons = new Dictionary<string, int>();
                foreach (var r in logs.Where(x => x.UserId == u.Id))
                {
                    var sec = Math.Max(0, ((r.EndedAt ?? now) - (r.StartedAt > day ? r.StartedAt : day)).TotalSeconds);
                    t[r.Status] = t.GetValueOrDefault(r.Status) + sec;
                    if (r.Status == "busy") reasons[r.Reason ?? "Khác"] = reasons.GetValueOrDefault(r.Reason ?? "Khác") + (int)sec;
                }
                var ss = sessBy.GetValueOrDefault(u.Id);
                var current = await db.Conversations.AsNoTracking().Where(c => c.OwnerId == u.Id && c.Status == "open")
                    .OrderBy(c => c.WaitingSince == null).ThenBy(c => c.WaitingSince).Take(8)
                    .Select(c => new { id = c.Id, name = c.Name, channel = c.Channel, waiting_since = c.WaitingSince, last_text = c.LastText }).ToListAsync();
                agents.Add(new
                {
                    id = u.Id, name = u.Name, email = u.Email, role = u.Role, team_name = teams.Get(u.TeamId), accept_chats = u.AcceptChats,
                    presence = u.Presence.NullIfEmpty() ?? "offline", reason = u.PresenceReason, since = u.PresenceSince, last_seen = u.PresenceAt,
                    open = openBy.GetValueOrDefault(u.Id), max_chats = u.MaxChats, waiting = waitBy.GetValueOrDefault(u.Id),
                    msgs_out_today = outBy.GetValueOrDefault(u.Id),
                    calls_today = callBy.GetValueOrDefault(u.Id)?.Total ?? 0, calls_answered_today = callBy.GetValueOrDefault(u.Id)?.Answered ?? 0,
                    calls_out_today = callBy.GetValueOrDefault(u.Id)?.Out ?? 0, talk_sec_today = callBy.GetValueOrDefault(u.Id)?.TalkSec ?? 0,
                    comments_handled_today = cm.Agents.GetValueOrDefault(u.Id)?.Handled ?? 0, comments_replies_today = cm.Agents.GetValueOrDefault(u.Id)?.Replies ?? 0,
                    comments_pending = cm.Agents.GetValueOrDefault(u.Id)?.Pending ?? 0, comments_overdue = cm.Agents.GetValueOrDefault(u.Id)?.Overdue ?? 0,
                    comments_oldest_sec = cm.Agents.GetValueOrDefault(u.Id)?.OldestSec, comments_frt_sec = cm.Agents.GetValueOrDefault(u.Id)?.FrtSec,
                    sessions_today = ss?.Sessions ?? 0,
                    handled_today = ss?.Closed ?? 0, avg_first_response_sec = ss?.FrtSec, sla_met_rate = ss?.SlaMetRate,
                    online_sec_today = (int)t["online"], busy_sec_today = (int)t["busy"], busy_reasons_today = reasons, current,
                });
            }
            var queueQ = db.Conversations.Where(c => c.Status == "open" && c.OwnerId == null);
            var queue = await queueQ.CountAsync();
            var oldest = await queueQ.MinAsync(c => c.WaitingSince);
            return new { agents, queue, comments = cm.Dict(), oldest_wait_sec = oldest is { } o ? (int?)(now - o).TotalSeconds : null, now, busy_reasons = Labels.BusyReasons };
        });

        api.MapPost("/monitor/agents/{uid:int}/presence", async (int uid, SetPresenceIn data, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var user = await ctx.CurrentUser(db);
            user.RequireLead();
            V.Pattern(V.Req(data.Status, "status", 0), "status", "^(online|busy|offline)$");
            V.Opt(data.Reason, "reason", 120);
            var u = await db.Users.FindAsync(uid) ?? throw ApiError.NotFound("Không tìm thấy nhân viên");
            var reason = data.Reason.NullIfEmpty() ?? (data.Status == "busy" ? "Quản lý đặt" : null);
            await ApplyPresence(db, core, u, data.Status!, reason, "supervisor");
            OpsLog.Agent("agent.status_by_supervisor", u, kv: new { supervisor = user.Email, to = data.Status, reason });
            return new { ok = true };
        });

        api.MapGet("/monitor/agents/{uid:int}/timeline", async (int uid, string? date, HttpContext ctx, AppDb db) =>
        {
            var user = await ctx.CurrentUser(db);
            user.RequireLead();
            var day = string.IsNullOrEmpty(date) ? Clock.VnMidnightUtc() : ParseDay(date);
            var end = day.AddDays(1);
            return await db.PresenceLogs.AsNoTracking().Where(p => p.UserId == uid && p.StartedAt < end && (p.EndedAt == null || p.EndedAt >= day))
                .OrderBy(p => p.StartedAt)
                .Select(r => new { status = r.Status, reason = r.Reason, source = r.Source, started_at = r.StartedAt, ended_at = r.EndedAt }).ToListAsync();
        });

        api.MapGet("/monitor/sessions", async (HttpContext ctx, AppDb db, string? agent_id, string? channel, string? status, string? date_from, string? date_to, string? q, int? page) =>
        {
            var user = await ctx.CurrentUser(db);
            user.RequireLead();
            var s = from x in db.Sessions.AsNoTracking() join c in db.Conversations.AsNoTracking() on x.ConversationId equals c.Id select new { x, c.Name, c.Contact };
            if (!string.IsNullOrEmpty(agent_id) && agent_id.All(char.IsDigit)) { var aid = int.Parse(agent_id); s = s.Where(r => r.x.AgentId == aid); }
            if (!string.IsNullOrEmpty(channel)) s = s.Where(r => r.x.Channel == channel);
            if (status == "open") s = s.Where(r => r.x.ClosedAt == null);
            else if (status == "closed") s = s.Where(r => r.x.ClosedAt != null);
            if (!string.IsNullOrEmpty(date_from)) { var f = ParseDay(date_from); s = s.Where(r => r.x.OpenedAt >= f); }
            if (!string.IsNullOrEmpty(date_to)) { var t = ParseDay(date_to).AddDays(1); s = s.Where(r => r.x.OpenedAt < t); }
            if (!string.IsNullOrEmpty(q))
            {
                var qq = q.Trim();
                var like = $"%{qq}%";
                s = s.Where(r => EF.Functions.ILike(r.x.Code, qq) || EF.Functions.ILike(r.Name!, like) || EF.Functions.ILike(r.Contact!, like));
            }
            var total = await s.CountAsync();
            const int size = 50;
            var pg = page ?? 1;
            var rows = await s.OrderByDescending(r => r.x.OpenedAt).Skip((Math.Max(1, pg) - 1) * size).Take(size).ToListAsync();
            var names = await db.UserNames();
            return new
            {
                total, page = pg, size,
                items = rows.Select(r => { var d = Dicts.Session(r.x, names); d["customer"] = r.Name; return d; }).ToList(),
            };
        });

        // ============================================================ routing configuration
        api.MapGet("/routing/settings", async (HttpContext ctx, AppDb db) =>
        {
            (await ctx.CurrentUser(db)).RequireLead();
            var d = J.Node(await RoutingCfg.Load(db))!.AsObject();
            d["strategies"] = J.Node(RoutingCfg.Strategies);
            return d;
        });

        api.MapPut("/routing/settings", async (JsonObject data, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            (await ctx.CurrentUser(db)).RequireLead();
            foreach (var (k, v) in data)
                if (RoutingCfg.Defaults.ContainsKey(k))
                    await SettingsStore.Set(db, k, v is null ? "" : PyStr(v).Trim());
            await db.SaveChangesAsync();
            await core.Dispatch();
            await db.SaveChangesAsync();
            core.Poke.Send("conv");
            return await RoutingCfg.Load(db);
        });

        api.MapGet("/routing/overview", async (HttpContext ctx, AppDb db, OmniCore core) =>
        {
            (await ctx.CurrentUser(db)).RequireLead();
            var used = await core.Load();
            var waiting = await db.Conversations.Where(c => c.Status == "open" && c.WaitingSince != null).GroupBy(c => c.OwnerId)
                .Select(g => new { g.Key, N = g.Count() }).ToListAsync();
            var teams = await db.TeamNames();
            var agents = (await db.Users.AsNoTracking().Where(u => u.Active).OrderBy(u => u.Name).ToListAsync()).Select(u => new
            {
                id = u.Id, name = u.Name, role = u.Role, presence = u.Presence, presence_at = u.PresenceAt, team_id = u.TeamId,
                team_name = teams.Get(u.TeamId), skills = u.Skills, max_chats = u.MaxChats, accept_chats = u.AcceptChats,
                open = used.GetValueOrDefault(u.Id), waiting = waiting.FirstOrDefault(w => w.Key == u.Id)?.N ?? 0,
                last_assigned_at = u.LastAssignedAt, last_reply_at = u.LastReplyAt,
            }).ToList();
            var c = await RoutingCfg.Load(db);
            var q = OmniCore.SortQueue(await db.Conversations.AsNoTracking().Where(x => x.Status == "open" && x.OwnerId == null).ToListAsync(), c, Clock.Now);
            var queue = q.Take(200).Select(x => new
            {
                id = x.Id, name = x.Name, channel = x.Channel, priority = x.Priority, vip = x.Vip, team_name = teams.Get(x.TeamId),
                skill = x.Skill, waiting_since = x.WaitingSince, sla_due_at = x.SlaDueAt, last_text = x.LastText,
            }).ToList();
            return new { stats = await core.Stats(), agents, queue };
        });

        api.MapPost("/routing/dispatch", async (HttpContext ctx, AppDb db, OmniCore core) =>
        {
            (await ctx.CurrentUser(db)).RequireLead();
            var n = await core.Dispatch();
            await db.SaveChangesAsync();
            core.Poke.Send("conv");
            return new { assigned = n };
        });

        api.MapPut("/routing/agents/{uid:int}", async (int uid, AgentIn data, HttpContext ctx, AppDb db) =>
        {
            (await ctx.CurrentUser(db)).RequireLead();
            V.Opt(data.Skills, "skills", 400);
            V.Range(data.MaxChats, "max_chats", 1, 100);
            var u = await db.Users.FindAsync(uid) ?? throw ApiError.NotFound("Not Found");
            u.TeamId = data.TeamId; u.Skills = (data.Skills ?? "").Trim().NullIfEmpty(); u.MaxChats = data.MaxChats; u.AcceptChats = data.AcceptChats;
            await db.SaveChangesAsync();
            return new { ok = true };
        });

        static void CheckRule(RuleIn d)
        {
            V.Req(d.Name, "name", 1, 200);
            V.Range(d.Priority, "priority", 0, 3);
        }
        static void CopyRule(RuleIn d, RoutingRule r)
        {
            r.Name = d.Name!; r.Position = d.Position; r.Active = d.Active; r.Channel = d.Channel; r.Keywords = d.Keywords;
            r.VipOnly = d.VipOnly; r.TeamId = d.TeamId; r.Skill = d.Skill; r.Priority = d.Priority;
        }

        api.MapGet("/routing/rules", async (HttpContext ctx, AppDb db) =>
        {
            (await ctx.CurrentUser(db)).RequireLead();
            return await db.RoutingRules.AsNoTracking().OrderBy(r => r.Position).ThenBy(r => r.Id).ToListAsync();
        });
        api.MapPost("/routing/rules", async (RuleIn data, HttpContext ctx, AppDb db) =>
        {
            (await ctx.CurrentUser(db)).RequireLead();
            CheckRule(data);
            var r = new RoutingRule();
            CopyRule(data, r);
            db.RoutingRules.Add(r);
            await db.SaveChangesAsync();
            return r;
        });
        api.MapPut("/routing/rules/{rid:int}", async (int rid, RuleIn data, HttpContext ctx, AppDb db) =>
        {
            (await ctx.CurrentUser(db)).RequireLead();
            CheckRule(data);
            var r = await db.RoutingRules.FindAsync(rid) ?? throw ApiError.NotFound("Not Found");
            CopyRule(data, r);
            await db.SaveChangesAsync();
            return r;
        });
        api.MapDelete("/routing/rules/{rid:int}", async (int rid, HttpContext ctx, AppDb db) =>
        {
            (await ctx.CurrentUser(db)).RequireLead();
            if (await db.RoutingRules.FindAsync(rid) is { } r) { db.RoutingRules.Remove(r); await db.SaveChangesAsync(); }
            return new { ok = true };
        });

        // ============================================================ quick replies
        static JsonObject Qr(QuickReply q) => J.Merge(q, new { shared = q.OwnerId is null });
        static void CheckQuick(QuickIn d)
        {
            V.Pattern(V.Req(d.Shortcut, "shortcut", 1, 50), "shortcut", @"^[\w\-]+$");
            V.Req(d.Title, "title", 1, 200);
            V.Req(d.Content, "content", 1, 4000);
        }
        static void QrCheck(QuickReply? q, User user)
        {
            if (q is null) throw ApiError.NotFound("Not Found");
            if (q.OwnerId is null && !user.SeesAll()) throw ApiError.Forbidden("Chỉ quản lý được sửa mẫu dùng chung");
            if (q.OwnerId is not null && q.OwnerId != user.Id) throw ApiError.Forbidden("Forbidden");
        }

        api.MapGet("/quick-replies", async (HttpContext ctx, AppDb db) =>
        {
            var user = await ctx.CurrentUser(db);
            return (await db.QuickReplies.AsNoTracking().Where(q => q.OwnerId == null || q.OwnerId == user.Id).OrderBy(q => q.Shortcut).ToListAsync()).Select(Qr);
        });
        api.MapPost("/quick-replies", async (QuickIn data, HttpContext ctx, AppDb db) =>
        {
            var user = await ctx.CurrentUser(db);
            CheckQuick(data);
            if (data.Shared && !user.SeesAll()) throw ApiError.Forbidden("Chỉ quản lý được tạo mẫu dùng chung — hãy bỏ chọn “Dùng chung”");
            var q = new QuickReply { Shortcut = data.Shortcut!.ToLowerInvariant(), Title = data.Title!, Content = data.Content!, OwnerId = data.Shared ? null : user.Id, CreatedAt = Clock.Now };
            db.QuickReplies.Add(q);
            await db.SaveChangesAsync();
            return Qr(q);
        });
        api.MapPut("/quick-replies/{qid:int}", async (int qid, QuickIn data, HttpContext ctx, AppDb db) =>
        {
            var user = await ctx.CurrentUser(db);
            CheckQuick(data);
            var q = await db.QuickReplies.FindAsync(qid);
            QrCheck(q, user);
            if (data.Shared && !user.SeesAll()) throw ApiError.Forbidden("Chỉ quản lý được tạo mẫu dùng chung");
            q!.Shortcut = data.Shortcut!.ToLowerInvariant(); q.Title = data.Title!; q.Content = data.Content!;
            q.OwnerId = data.Shared ? null : q.OwnerId ?? user.Id;
            await db.SaveChangesAsync();
            return Qr(q);
        });
        api.MapDelete("/quick-replies/{qid:int}", async (int qid, HttpContext ctx, AppDb db) =>
        {
            var user = await ctx.CurrentUser(db);
            var q = await db.QuickReplies.FindAsync(qid);
            QrCheck(q, user);
            db.QuickReplies.Remove(q!);
            await db.SaveChangesAsync();
            return new { ok = true };
        });

        // ============================================================ internal chat
        static string Dm(int a, int b) => $"dm:{Math.Min(a, b)}:{Math.Max(a, b)}";
        static bool CanRoom(string room, User user) =>
            room == "all" || (room.StartsWith("team:") ? user.SeesAll() || room == $"team:{user.TeamId}"
                : room.StartsWith("dm:") && room.Split(':')[1..].Contains(user.Id.ToString()));

        static async Task<List<Dictionary<string, object?>>> Rooms(User user, AppDb db)
        {
            var rooms = new List<Dictionary<string, object?>> { new() { ["room"] = "all", ["name"] = "Kênh chung", ["kind"] = "all" } };
            foreach (var t in await db.Teams.AsNoTracking().OrderBy(t => t.Name).ToListAsync())
                if (user.SeesAll() || user.TeamId == t.Id)
                    rooms.Add(new() { ["room"] = $"team:{t.Id}", ["name"] = $"Nhóm {t.Name}", ["kind"] = "team" });
            foreach (var u in await db.Users.AsNoTracking().Where(u => u.Active && u.Id != user.Id).OrderBy(u => u.Name).ToListAsync())
                rooms.Add(new() { ["room"] = Dm(user.Id, u.Id), ["name"] = u.Name, ["kind"] = "dm", ["user_id"] = u.Id, ["presence"] = u.Presence });
            var reads = await db.InternalReads.Where(r => r.UserId == user.Id).ToDictionaryAsync(r => r.Room, r => r.LastId);
            var keys = rooms.Select(r => (string)r["room"]!).ToList();
            var lastIds = db.InternalMessages.Where(m => keys.Contains(m.Room)).GroupBy(m => m.Room).Select(g => g.Max(m => m.Id));
            var last = await db.InternalMessages.Where(m => lastIds.Contains(m.Id)).ToDictionaryAsync(m => m.Room);
            foreach (var r in rooms)
            {
                var room = (string)r["room"]!;
                var lm = last.GetValueOrDefault(room);
                r["last_text"] = lm is null ? null : !string.IsNullOrEmpty(lm.Text) ? lm.Text.Trunc(120) : AttLabel(lm.Attachments);
                r["last_at"] = lm?.CreatedAt;
                var seen = reads.GetValueOrDefault(room);
                r["unread"] = lm is not null && lm.Id > seen
                    ? await db.InternalMessages.CountAsync(m => m.Room == room && m.Id > seen && m.UserId != user.Id) : 0;
            }
            return rooms;
        }

        api.MapGet("/internal/rooms", async (HttpContext ctx, AppDb db) => await Rooms(await ctx.CurrentUser(db), db));
        api.MapGet("/internal/unread", async (HttpContext ctx, AppDb db) =>
            new { count = (await Rooms(await ctx.CurrentUser(db), db)).Sum(r => (int)r["unread"]!) });

        static string? AttLabel(string? json)
        {
            var a = ParseAtts(json);
            if (a.Count == 0) return null;
            return a[0]?["type"]?.ToString() switch { "image" => "[Hình ảnh]", "video" => "[Video]", "sticker" => "[Sticker]", "audio" => "[Âm thanh]", _ => "[Tệp] " + a[0]?["name"] };
        }
        static JsonArray ParseAtts(string? json)
        {
            if (string.IsNullOrEmpty(json)) return [];
            try { return JsonNode.Parse(json) as JsonArray ?? []; } catch (JsonException) { return []; }
        }
        var ReactSet = new[] { "👍", "❤️", "😆", "😮", "😢", "😡" };
        static Dictionary<string, List<int>> ParseRx(string? json)
        {
            if (string.IsNullOrEmpty(json)) return [];
            try { return JsonSerializer.Deserialize<Dictionary<string, List<int>>>(json) ?? []; } catch (JsonException) { return []; }
        }
        static List<object> RxOut(InternalMessage m, Dictionary<int, string> names, int me) =>
            ParseRx(m.Reactions).Where(kv => kv.Value.Count > 0).Select(kv => (object)new { emoji = kv.Key, count = kv.Value.Count, mine = kv.Value.Contains(me), users = kv.Value.Select(u => names.Get(u) ?? "?").ToList() }).ToList();
        static object MsgOut(InternalMessage m, Dictionary<int, string> names, int me) =>
            J.Merge(m, new { user_name = names.Get(m.UserId), attachments = ParseAtts(m.Attachments), reactions = RxOut(m, names, me) });

        static async Task MarkRead(AppDb db, int uid, string room, int id, bool max)
        {
            var rd = await db.InternalReads.FindAsync(uid, room);
            if (rd is null) db.InternalReads.Add(new InternalRead { UserId = uid, Room = room, LastId = id });
            else rd.LastId = max ? Math.Max(rd.LastId, id) : id;
        }

        api.MapGet("/internal/messages", async (string room, int? after, int? limit, HttpContext ctx, AppDb db) =>
        {
            var user = await ctx.CurrentUser(db);
            if (!CanRoom(room, user)) throw ApiError.Forbidden("Forbidden");
            var aft = after ?? 0;
            var rows = await db.InternalMessages.AsNoTracking().Where(m => m.Room == room && m.Id > aft).OrderByDescending(m => m.Id).Take(Math.Clamp(limit ?? 300, 1, 300)).ToListAsync();
            rows.Reverse();
            var names = await db.UserNames();
            if (rows.Count > 0)
            {
                await MarkRead(db, user.Id, room, rows[^1].Id, true);
                await db.SaveChangesAsync();
            }
            return rows.Select(m => MsgOut(m, names, user.Id));
        });

        api.MapPost("/internal/messages", async (InternalIn data, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var user = await ctx.CurrentUser(db);
            V.Req(data.Room, "room", 0, 50);
            var atts = new JsonArray();
            if (!string.IsNullOrEmpty(data.Sticker))
            {
                if (!System.Text.RegularExpressions.Regex.IsMatch(data.Sticker, "^[a-z0-9-]{1,40}$")) throw ApiError.Bad("Sticker không hợp lệ");
                atts.Add(J.Node(new Dictionary<string, object?> { ["type"] = "sticker", ["url"] = $"/stickers/{data.Sticker}.png", ["name"] = data.Sticker }));
            }
            foreach (var uid in (data.UploadIds ?? []).Distinct().Take(10))
            {
                var up = await db.Uploads.FindAsync(uid) ?? throw ApiError.NotFound("Không tìm thấy tệp đã tải lên");
                atts.Add(J.Node(Omini.Shared.Files.FileStore.Att(up)));
            }
            var text = (data.Text ?? "").Trim();
            if (text.Length > 4000) throw new ApiError(422, "text: Tối đa 4000 ký tự");
            if (text.Length == 0 && atts.Count == 0) throw new ApiError(422, "text: Nhập nội dung hoặc đính kèm ảnh / video / tệp");
            if (!CanRoom(data.Room!, user)) throw ApiError.Forbidden("Forbidden");
            var m = new InternalMessage { Room = data.Room!, UserId = user.Id, Text = text, ConversationId = data.ConversationId, Attachments = atts.Count > 0 ? atts.ToJsonString() : null, CreatedAt = Clock.Now };
            db.InternalMessages.Add(m);
            await db.SaveChangesAsync();
            await MarkRead(db, user.Id, data.Room!, m.Id, false);
            await db.SaveChangesAsync();
            core.Poke.Send("internal");
            return MsgOut(m, await db.UserNames(), user.Id);
        });

        // thả / gỡ cảm xúc vào tin nhắn nội bộ: mỗi người một cảm xúc cho mỗi tin; thả lại đúng loại đang có thì gỡ
        api.MapPost("/internal/messages/{id:int}/react", async (int id, JsonObject b, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var user = await ctx.CurrentUser(db);
            var m = await db.InternalMessages.FindAsync(id) ?? throw ApiError.NotFound("Không tìm thấy tin nhắn");
            if (!CanRoom(m.Room, user)) throw ApiError.Forbidden("Forbidden");
            var emoji = b.Str("emoji") ?? "";
            if (!ReactSet.Contains(emoji)) throw ApiError.Bad("Cảm xúc không hợp lệ");
            var rx = ParseRx(m.Reactions);
            var had = rx.GetValueOrDefault(emoji)?.Contains(user.Id) == true;
            foreach (var k in rx.Keys.ToList()) { rx[k].Remove(user.Id); if (rx[k].Count == 0) rx.Remove(k); }
            if (!had) { if (!rx.TryGetValue(emoji, out var l)) rx[emoji] = l = []; l.Add(user.Id); }
            m.Reactions = rx.Count > 0 ? JsonSerializer.Serialize(rx) : null;
            m.ReactionAt = Clock.Now;
            await db.SaveChangesAsync();
            core.Poke.Send("internal");
            return new { id = m.Id, reactions = RxOut(m, await db.UserNames(), user.Id) };
        });

        // ============================================================ interaction history
        api.MapGet("/history/{rtype}/{rid:int}", async (string rtype, int rid, HttpContext ctx, AppDb db) =>
        {
            var user = await ctx.CurrentUser(db);
            if (rtype is not ("customer" or "lead")) throw ApiError.NotFound("Not Found");
            IOwned? obj = rtype == "customer" ? await db.Customers.FindAsync(rid) : await db.Leads.FindAsync(rid);
            if (obj is null) throw ApiError.NotFound("Not Found");
            if (!user.SeesAll() && obj.OwnerId is not null && obj.OwnerId != user.Id) throw ApiError.Forbidden("Forbidden");
            List<Conversation> convs;
            if (obj is Customer cu)
            {
                var leadIds = db.Leads.Where(l => l.Status == "converted" && l.Name == cu.Name).Select(l => l.Id);
                convs = await db.Conversations.AsNoTracking().Where(c => c.CustomerId == rid || (c.LeadId != null && leadIds.Contains(c.LeadId.Value))).ToListAsync();
            }
            else convs = await db.Conversations.AsNoTracking().Where(c => c.LeadId == rid).ToListAsync();
            var names = await db.UserNames();
            var items = new List<Dictionary<string, object?>>();
            var byId = convs.ToDictionary(c => c.Id);
            if (byId.Count > 0)
            {
                var ids = byId.Keys.ToList();
                foreach (var m in await db.Messages.AsNoTracking().Where(m => ids.Contains(m.ConversationId) && (m.Direction == "in" || m.Direction == "out" || m.Direction == "note"))
                             .OrderByDescending(m => m.Id).Take(500).ToListAsync())
                {
                    var c = byId[m.ConversationId];
                    items.Add(new()
                    {
                        ["at"] = m.CreatedAt, ["kind"] = "message", ["channel"] = c.Channel, ["direction"] = m.Direction,
                        ["text"] = m.Text.NullIfEmpty() ?? Dicts.Preview(null, Dicts.Atts(m.Attachments)),
                        ["who"] = m.Direction != "in" ? names.Get(m.SenderUserId) : c.Name, ["conversation_id"] = c.Id,
                    });
                }
            }
            foreach (var a in await db.Activities.AsNoTracking().Where(a => a.RelatedType == rtype && a.RelatedId == rid).Take(300).ToListAsync())
                items.Add(new() { ["at"] = a.CreatedAt, ["kind"] = "activity", ["channel"] = a.Kind, ["direction"] = null, ["text"] = a.Content, ["who"] = names.Get(a.UserId) });
            var leadIdsList = rtype == "lead" ? [rid] : convs.Where(c => c.LeadId != null).Select(c => c.LeadId!.Value).ToList();
            if (leadIdsList.Count > 0)
                foreach (var fc in await db.FbComments.AsNoTracking().Where(f => f.LeadId != null && leadIdsList.Contains(f.LeadId.Value)).ToListAsync())
                    items.Add(new() { ["at"] = fc.CreatedTime, ["kind"] = "message", ["channel"] = "comment", ["direction"] = "in", ["text"] = fc.Message, ["who"] = fc.FromName });
            items = items.OrderByDescending(x => x["at"] as DateTime? ?? DateTime.MinValue).ToList();
            var summary = new Dictionary<string, int>();
            foreach (var c in convs) summary[c.Channel] = summary.GetValueOrDefault(c.Channel) + 1;
            return new
            {
                conversations = convs.Select(c => new { id = c.Id, channel = c.Channel, name = c.Name, status = c.Status, last_text = c.LastText, last_message_at = c.LastMessageAt, owner_name = names.Get(c.OwnerId) }),
                channels = summary, items = items.Take(500),
            };
        });

        // ============================================================ email compose
        api.MapPost("/email/compose", async (ComposeIn data, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var user = await ctx.CurrentUser(db);
            V.Pattern(V.Req(data.To, "to", 3, 200), "to", @"^[^@\s]+@[^@\s]+\.[^@\s]+$");
            V.Opt(data.Name, "name", 200);
            V.Req(data.Subject, "subject", 1, 300);
            V.Req(data.Text, "text", 1, 20000);
            var addr = data.To!.Trim().ToLowerInvariant();
            string mid;
            try { mid = await core.SmtpSend(addr, data.Subject!, data.Text!); }
            catch (ChannelError e) { throw ApiError.Bad(e.Message); }
            var conv = await db.Conversations.FirstOrDefaultAsync(c => c.Channel == "email" && c.ExternalUserId == addr);
            if (conv is null)
            {
                conv = new Conversation
                {
                    Channel = "email", ExternalUserId = addr, Name = data.Name.NullIfEmpty() ?? addr, Contact = addr, Status = "open", Priority = 1,
                    OwnerId = user.Id, AssignedAt = Clock.Now, CreatedAt = Clock.Now, LastMessageAt = Clock.Now,
                };
                db.Conversations.Add(conv);
                await db.SaveChangesAsync();
            }
            conv.Subject = data.Subject;
            conv.CustomerId = data.CustomerId is > 0 ? data.CustomerId : conv.CustomerId;
            conv.LeadId = data.LeadId is > 0 ? data.LeadId : conv.LeadId;
            await core.LinkCustomer(conv, addr);
            if (conv.Status == "closed") conv.Status = "open";
            if (conv.OwnerId is null) { conv.OwnerId = user.Id; conv.AssignedAt = Clock.Now; }
            var sess = await core.SessionOnMessage(conv, "out", user);
            db.Messages.Add(new Message
            {
                ConversationId = conv.Id, Direction = "out", Text = $"[{data.Subject}]\n{data.Text}", ExternalId = mid,
                SenderUserId = user.Id, SessionId = sess.Id, CreatedAt = Clock.Now,
            });
            OpsLog.Event("msg.out", conv, sess, user, kv: new { source = "email_compose", subject = data.Subject, ext_msg = mid, len = data.Text!.Length, text = OpsLog.TextField(data.Text) });
            conv.LastText = data.Text.Trunc(300); conv.LastMessageAt = Clock.Now;
            if (conv.CustomerId is int cid)
                db.Activities.Add(new Activity { Kind = "email", RelatedType = "customer", RelatedId = cid, UserId = user.Id, Content = $"Gửi email: {data.Subject}", CreatedAt = Clock.Now });
            await db.SaveChangesAsync();
            core.Poke.Send("conv");
            return new { conversation_id = conv.Id };
        });

        // ============================================================ channel settings (admin)
        api.MapGet("/channels", async (HttpContext ctx, AppDb db, OmniCore core) =>
        {
            await ctx.RequireAdmin(db);
            var b = (Environment.GetEnvironmentVariable("PUBLIC_URL").NullIfEmpty() ?? $"{ctx.Request.Scheme}://{ctx.Request.Host}{ctx.Request.PathBase}").TrimEnd('/');
            var cfg = await core.Settings(true);
            if (string.IsNullOrEmpty(cfg.Get("livechat_key"))) await core.SetSetting("livechat_key", Hex(10));
            if (string.IsNullOrEmpty(cfg.Get("sms_inbound_key"))) await core.SetSetting("sms_inbound_key", Hex(12));
            await db.SaveChangesAsync();
            cfg = await core.Settings(true);
            var d = await core.PublicView();
            d["base_url"] = b;
            d["zalo_webhook"] = $"{b}/api/webhooks/zalo";
            d["messenger_webhook"] = $"{b}/api/webhooks/messenger";
            d["whatsapp_webhook"] = $"{b}/api/webhooks/whatsapp";
            d["sms_webhook"] = $"{b}/api/webhooks/sms";
            d["sms_generic_webhook"] = $"{b}/api/webhooks/sms?key={cfg.Get("sms_inbound_key")}";
            return Results.Json(d, J.Opts);
        });

        api.MapPut("/channels", async (JsonObject data, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            await ctx.RequireAdmin(db);
            foreach (var (k, v) in data)
            {
                if (OmniCore.SecretKeys.Contains(k))
                {
                    if (ConversationApi.Truthy(v) && !PyStr(v).Contains("••")) // giá trị bị che = không đổi
                    {
                        await core.SetSetting(k, PyStr(v).Trim());
                        if (k == "zalo_access_token") await core.SetSetting("zalo_token_expires", null);
                    }
                }
                else if (OmniCore.PublicKeys.Contains(k)) await core.SetSetting(k, v is null ? null : PyStr(v).Trim());
            }
            if (data["clear"] is JsonArray clear)
                foreach (var k in clear.Select(x => x?.ToString()))
                    if (k is not null && OmniCore.SecretKeys.Contains(k)) await core.SetSetting(k, null);
            await db.SaveChangesAsync();
            return Results.Json(await core.PublicView(), J.Opts);
        });

        api.MapPost("/channels/{channel}/test", async (string channel, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            await ctx.RequireAdmin(db);
            if (!OmniCore.Testers.Contains(channel)) throw ApiError.NotFound("Not Found");
            try { return new { ok = true, name = await core.TestChannel(channel) }; }
            catch (Exception e) when (e is not ApiError) { throw ApiError.Bad(e.Message); }
            finally { await db.SaveChangesAsync(); }
        });

        api.MapPost("/channels/zalo/refresh", async (HttpContext ctx, AppDb db, OmniCore core) =>
        {
            await ctx.RequireAdmin(db);
            try { await core.ZaloRefresh(); }
            catch (ChannelError e) { throw ApiError.Bad(e.Message); }
            await db.SaveChangesAsync();
            return new { ok = true };
        });
    }

    /// <summary>str(v) của Python cho giá trị JSON (True/False, số, chuỗi).</summary>
    public static string PyStr(JsonNode? v) => v switch
    {
        null => "None",
        JsonValue x when x.GetValueKind() == JsonValueKind.String => x.GetValue<string>(),
        JsonValue x when x.GetValueKind() == JsonValueKind.True => "True",
        JsonValue x when x.GetValueKind() == JsonValueKind.False => "False",
        _ => v.ToJsonString(),
    };
}
