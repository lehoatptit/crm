using Stopwatch = System.Diagnostics.Stopwatch;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Omini.Conversations;
using Omini.Shared.Data;
using Omini.Shared.Domain;
using Omini.Shared.Files;
using Omini.Shared.Logging;
using Omini.Shared.Web;

namespace Omini.Omnichannel;

public record SendIn(string? Text, List<int>? Attachments);
public record CloseIn(string? Category, string? Result = "resolved", string? Note = null, bool? SendSurvey = null);
public record TicketIn(string? Category, string? Result, string? Note);

/// <summary>Hộp thư hợp nhất: hội thoại, tin nhắn, ghi chú, nhận xử lý, chuyển, đóng case + phiếu, khảo sát.</summary>
public static class ConversationApi
{
    public static async Task<bool> IsClaim(AppDb db) => RoutingCfg.ClaimMode(await RoutingCfg.Load(db));

    public static async Task<Conversation> GetConv(int cid, User user, AppDb db)
    {
        var c = await db.Conversations.FindAsync(cid);
        if (c is { Status: "open" } && await IsClaim(db)) return c; // chế độ nhận: mọi nhân viên thấy mọi tương tác đang mở
        if (c is null) throw ApiError.NotFound();
        if (!user.SeesAll() && c.OwnerId is not null && c.OwnerId != user.Id) throw ApiError.Forbidden("Bạn không có quyền với bản ghi này");
        return c;
    }

    static async Task<IQueryable<Conversation>> Scope(User user, AppDb db)
    {
        var s = db.Conversations.AsNoTracking();
        if (!user.SeesAll())
            s = await IsClaim(db)
                ? s.Where(c => c.OwnerId == user.Id || c.Status == "open")
                : s.Where(c => c.OwnerId == user.Id || (c.OwnerId == null && c.Status == "open"));
        return s;
    }

    static async Task CanClose(Conversation c, User user, AppDb db)
    {
        if (c.OwnerId == user.Id || user.SeesAll()) return;
        if (await IsClaim(db) || c.OwnerId is not null) throw ApiError.Forbidden("Chỉ người đang xử lý hoặc quản lý được đóng case");
    }

    static async Task<JsonObject> ConvOut(Conversation c, AppDb db) => Dicts.Conv(c, await db.UserNames(), await db.TeamNames());

    static bool QBool(string? v) => v?.ToLowerInvariant() is "1" or "true" or "t" or "yes" or "y" or "on";

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/conversations", async (HttpContext ctx, AppDb db, string? q, string? channel, string? unread, string? mine, string? view) =>
        {
            var user = await ctx.CurrentUser(db);
            var s = await Scope(user, db);
            if (!string.IsNullOrEmpty(q))
            {
                var like = $"%{q}%";
                s = s.Where(c => EF.Functions.ILike(c.Name!, like) || EF.Functions.ILike(c.LastText!, like)
                                 || EF.Functions.ILike(c.Contact!, like) || EF.Functions.ILike(c.ExternalUserId, like));
            }
            if (!string.IsNullOrEmpty(channel)) s = s.Where(c => c.Channel == channel);
            if (QBool(unread)) s = s.Where(c => c.Unread > 0);
            var now = Clock.Now;
            if (QBool(mine) || view == "mine") s = s.Where(c => c.OwnerId == user.Id && c.Status == "open");
            else if (view == "queue") s = s.Where(c => c.OwnerId == null && c.Status == "open");
            else if (view == "waiting") s = s.Where(c => c.WaitingSince != null && c.Status == "open");
            else if (view == "overdue") s = s.Where(c => c.SlaDueAt < now && c.Status == "open");
            else if (view == "open") s = s.Where(c => c.Status == "open");
            else if (view == "closed") s = s.Where(c => c.Status == "closed");
            var (names, teams) = (await db.UserNames(), await db.TeamNames());
            return (await s.OrderByDescending(c => c.LastMessageAt).Take(300).ToListAsync()).Select(c => Dicts.Conv(c, names, teams));
        });

        api.MapGet("/conversations/unread", async (HttpContext ctx, AppDb db) =>
        {
            var user = await ctx.CurrentUser(db);
            var claim = await IsClaim(db);
            var s = (await Scope(user, db)).Where(c => c.Unread > 0);
            if (claim && !user.SeesAll()) s = s.Where(c => c.OwnerId == null || c.OwnerId == user.Id);
            var open = db.Conversations.Where(c => c.Status == "open");
            var alerts = await db.Conversations.AsNoTracking()
                .Where(c => c.Status == "open" && c.Unread > 0 && (c.OwnerId == null || c.OwnerId == user.Id))
                .OrderByDescending(c => c.LastMessageAt).Take(10).ToListAsync();
            return new
            {
                count = await s.CountAsync(),
                mine = await open.CountAsync(c => c.OwnerId == user.Id),
                queue = await open.CountAsync(c => c.OwnerId == null),
                presence = user.Presence, claim_mode = claim,
                alerts = alerts.Select(c => new
                {
                    id = c.Id, name = c.Name, channel = c.Channel, text = c.LastText, mine = c.OwnerId == user.Id,
                    key = $"{c.Id}:{c.LastMessageAt:yyyy-MM-dd HH:mm:ss.ffffff}",
                }),
            };
        });

        api.MapGet("/conversations/{cid:int}", async (int cid, int? after, HttpContext ctx, AppDb db) =>
        {
            var user = await ctx.CurrentUser(db);
            var c = await GetConv(cid, user, db);
            var aft = after ?? 0;
            var names = await db.UserNames();
            var claim = await IsClaim(db);
            var msgs = await db.Messages.AsNoTracking().Where(m => m.ConversationId == cid && m.Id > aft).OrderByDescending(m => m.Id).Take(500).ToListAsync();
            if (c.Unread != 0 && (c.OwnerId == user.Id || (!claim && (user.SeesAll() || c.OwnerId is null))))
            {
                c.Unread = 0;
                await db.SaveChangesAsync();
            }
            var d = Dicts.Conv(c, names, await db.TeamNames());
            msgs.Reverse();
            d["messages"] = new JsonArray(msgs.Select(m => (JsonNode)Dicts.Msg(m, names)).ToArray());
            d["claim_mode"] = claim;
            var ss = await db.Sessions.AsNoTracking().Where(x => x.ConversationId == c.Id).OrderByDescending(x => x.Id).Take(30).ToListAsync();
            var ids = ss.Select(x => x.Id).ToList();
            var tks = await db.CaseTickets.AsNoTracking().Where(t => ids.Contains(t.SessionId)).ToDictionaryAsync(t => t.SessionId);
            var svs = await db.Surveys.AsNoTracking().Where(v => ids.Contains(v.SessionId)).ToDictionaryAsync(v => v.SessionId);
            d["sessions"] = J.Node(ss.Select(x =>
            {
                var sd = Dicts.Session(x, names);
                sd["ticket"] = Dicts.Ticket(tks.GetValueOrDefault(x.Id), names);
                sd["survey"] = Dicts.Survey(svs.GetValueOrDefault(x.Id));
                return sd;
            }).ToList());
            var cc = await RoutingCfg.Load(db);
            d["close_options"] = J.Node(new
            {
                categories = RoutingCfg.Categories(cc),
                results = Labels.Results.Where(kv => kv.Key != "auto").ToDictionary(kv => kv.Key, kv => kv.Value),
                note_required = (cc.Get("ticket_note_required") ?? "1") == "1",
                survey_enabled = cc.Get("survey_enabled") == "1",
            });
            d["session_code"] = ss.FirstOrDefault(x => x.Id == c.SessionId)?.Code;
            if (c.LeadId is int lid && await db.Leads.FindAsync(lid) is { } l)
                d["lead"] = J.Node(new { id = l.Id, name = l.Name, status = l.Status, score = l.Score });
            if (c.CustomerId is int cuid && await db.Customers.FindAsync(cuid) is { } cu)
                d["customer"] = J.Node(new { id = cu.Id, name = cu.Name, phone = cu.Phone, email = cu.Email, vip = cu.Vip });
            if (aft == 0)
            {
                var (custId, leadId, contact) = (c.CustomerId, c.LeadId, c.Contact.NullIfEmpty());
                if (custId is not null || leadId is not null || contact is not null)
                {
                    var rel = await db.Conversations.AsNoTracking()
                        .Where(x => x.Id != c.Id && ((custId != null && x.CustomerId == custId) || (leadId != null && x.LeadId == leadId) || (contact != null && x.Contact == contact)))
                        .OrderByDescending(x => x.LastMessageAt).Take(20).ToListAsync();
                    d["related"] = J.Node(rel.Select(x => new
                    {
                        id = x.Id, channel = x.Channel, name = x.Name, status = x.Status, last_text = x.LastText,
                        last_message_at = x.LastMessageAt, owner_name = names.Get(x.OwnerId),
                    }).ToList());
                }
                else d["related"] = new JsonArray();
            }
            return d;
        });

        api.MapPost("/conversations/{cid:int}/messages", async (int cid, SendIn data, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var user = await ctx.CurrentUser(db);
            V.Opt(data.Text, "text", 2000);
            if ((data.Attachments?.Count ?? 0) > 10) throw new ApiError(422, "attachments: List should have at most 10 items after validation");
            var c = await GetConv(cid, user, db);
            (int, string)? blocked = null;
            if (await IsClaim(db))
            {
                if (c.OwnerId is null) blocked = (409, "Hãy bấm «Nhận xử lý» trước khi trả lời khách");
                else if (c.OwnerId != user.Id) blocked = (403, $"{(await db.UserNames()).Get(c.OwnerId) ?? "Nhân viên khác"} đang xử lý tương tác này");
            }
            else if (c.OwnerId is not null && c.OwnerId != user.Id && !user.SeesAll()) blocked = (403, "Tương tác này đã giao cho nhân viên khác");
            if (blocked is var (st, why))
            {
                OpsLog.Event("msg.blocked", c, null, user, LogLevel.Warning, new { owner = c.OwnerId, reason = why });
                throw new ApiError(st, why);
            }
            var text = (data.Text ?? "").Trim();
            var ups = await MyUploads(db, data.Attachments, user);
            if (text == "" && ups.Count == 0) throw ApiError.Bad("Nhập tin nhắn hoặc chọn tệp đính kèm");
            foreach (var up in ups) up.ConversationId = c.Id;
            var atts = ups.Select(FileStore.Att).ToList();
            var m = new Message
            {
                ConversationId = c.Id, Direction = "out", Text = text == "" ? null : text, SenderUserId = user.Id,
                Attachments = atts.Count > 0 ? J.Dumps(atts) : null, CreatedAt = Clock.Now,
            };
            var sw = Stopwatch.StartNew();
            try { m.ExternalId = await core.Send(c, text, ups); }
            catch (Exception e) { m.Status = "failed"; m.Error = e.Message.Trunc(500); }
            var latency = (int)sw.ElapsedMilliseconds;
            db.Messages.Add(m);
            ConversationSession? sess;
            if (m.Status != "failed")
            {
                c.LastText = Dicts.Preview(text, (JsonArray?)J.Node(atts)); c.LastMessageAt = Clock.Now;
                await core.OnAgentReply(c, user);
                sess = await core.SessionOnMessage(c, "out", user);
            }
            else sess = await core.CurrentSession(c);
            m.SessionId = sess?.Id ?? c.SessionId;
            OpsLog.Event("msg.out", c, sess, user, m.Status == "failed" ? LogLevel.Error : LogLevel.Information, new
            {
                source = "crm", status = m.Status ?? "ok", error = m.Error, ext_msg = m.ExternalId, latency_ms = latency, len = text.Length,
                text = OpsLog.TextField(text), files = ups.Count > 0 ? string.Join(",", ups.Select(u => $"{u.Name}({u.Size}B)")) : null,
            });
            await db.SaveChangesAsync();
            core.Poke.Send("conv");
            return Dicts.Msg(m, await db.UserNames());
        });

        api.MapPost("/conversations/{cid:int}/notes", async (int cid, SendIn data, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var user = await ctx.CurrentUser(db);
            V.Opt(data.Text, "text", 2000);
            var c = await GetConv(cid, user, db);
            if (string.IsNullOrWhiteSpace(data.Text)) throw ApiError.Bad("Nhập nội dung ghi chú");
            var m = new Message { ConversationId = c.Id, Direction = "note", Text = data.Text, SenderUserId = user.Id, SessionId = c.SessionId, CreatedAt = Clock.Now };
            db.Messages.Add(m);
            OpsLog.Event("note.add", c, null, user, kv: new { len = data.Text!.Length, text = OpsLog.TextField(data.Text) });
            await db.SaveChangesAsync();
            core.Poke.Send("conv");
            return Dicts.Msg(m, await db.UserNames());
        });

        api.MapPost("/conversations/{cid:int}/close", async (int cid, CloseIn data, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var user = await ctx.CurrentUser(db);
            V.Opt(data.Category, "category", 60); V.Opt(data.Result, "result", 20); V.Opt(data.Note, "note", 4000);
            var c = await GetConv(cid, user, db);
            await CanClose(c, user, db);
            CaseTicket t; Survey? sv;
            await using (var tx = await db.Database.BeginTransactionAsync())
            {
                try
                {
                    (t, sv) = await core.CloseCase(c, user, data.Category, data.Result, data.Note, data.SendSurvey);
                    await db.SaveChangesAsync();
                    await tx.CommitAsync();
                }
                catch (CaseError) { await tx.RollbackAsync(); db.ChangeTracker.Clear(); throw; }
                catch (DbUpdateException) { await tx.RollbackAsync(); db.ChangeTracker.Clear(); throw new ApiError(409, "Case này đã có phiếu hỗ trợ (vừa được lưu ở nơi khác)"); }
            }
            core.Poke.Send("conv");
            var names = await db.UserNames();
            return new { ticket = Dicts.Ticket(t, names), survey = Dicts.Survey(sv), conversation = Dicts.Conv(c, names, await db.TeamNames()) };
        });

        api.MapPut("/tickets/{tid:int}", async (int tid, TicketIn data, HttpContext ctx, AppDb db) =>
        {
            var user = await ctx.CurrentUser(db);
            V.Opt(data.Category, "category", 60); V.Opt(data.Result, "result", 20); V.Opt(data.Note, "note", 4000);
            var t = await db.CaseTickets.FindAsync(tid) ?? throw ApiError.NotFound("Không tìm thấy phiếu");
            if (!(user.SeesAll() || t.AgentId == user.Id || t.CreatedBy == user.Id)) throw ApiError.Forbidden("Bạn không sửa được phiếu này");
            if (data.Note is not null)
            {
                if (data.Note.Trim() == "" && ((await RoutingCfg.Load(db)).Get("ticket_note_required") ?? "1") == "1") throw ApiError.Bad("Ghi chú không được để trống");
                t.Note = data.Note.Trim();
            }
            if (data.Category is not null) t.Category = data.Category.Trim().Trunc(60).NullIfEmpty();
            if (data.Result is not null && Labels.Results.ContainsKey(data.Result)) t.Result = data.Result;
            t.UpdatedAt = Clock.Now; t.UpdatedBy = user.Id;
            var conv = await db.Conversations.FindAsync(t.ConversationId);
            OpsLog.Event("ticket.update", conv, await db.Sessions.FindAsync(t.SessionId), user, kv: new { ticket = t.Code, category = t.Category, result = t.Result, note = OpsLog.TextField(t.Note) });
            await db.SaveChangesAsync();
            return Dicts.Ticket(t, await db.UserNames());
        });

        api.MapPost("/conversations/{cid:int}/survey", async (int cid, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var user = await ctx.CurrentUser(db);
            var c = await GetConv(cid, user, db);
            await CanClose(c, user, db);
            var sess = await db.Sessions.Where(s => s.ConversationId == c.Id && s.ClosedAt != null).OrderByDescending(s => s.Id).FirstOrDefaultAsync()
                       ?? throw ApiError.Bad("Chưa có case nào đã đóng");
            var sv = await core.SendSurveyMsg(c, sess, user) ?? throw new ApiError(409, $"Case {sess.Code} đã gửi khảo sát");
            await db.SaveChangesAsync();
            core.Poke.Send("conv");
            return Dicts.Survey(sv);
        });

        api.MapPost("/conversations/{cid:int}/profile", async (int cid, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var user = await ctx.CurrentUser(db);
            var c = await GetConv(cid, user, db);
            try { await core.RefreshProfile(c, force: true); }
            catch (ChannelError e) { throw ApiError.Bad(e.Message); }
            await db.SaveChangesAsync();
            core.Poke.Send("conv");
            return await ConvOut(c, db);
        });

        api.MapPost("/conversations/{cid:int}/claim", async (int cid, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var user = await ctx.CurrentUser(db);
            var c = await GetConv(cid, user, db);
            if (c.OwnerId == user.Id && c.Status == "open") return await ConvOut(c, db);
            if (c.OwnerId is not null && c.Status == "open")
            {
                OpsLog.Event("conv.claim_conflict", c, null, user, LogLevel.Warning, new { owner = c.OwnerId });
                throw new ApiError(409, $"{(await db.UserNames()).Get(c.OwnerId) ?? "Nhân viên khác"} đã nhận xử lý tương tác này");
            }
            await using var tx = await db.Database.BeginTransactionAsync();
            if (c.Status == "closed")
            {
                c.Status = "open";
                if (c.OwnerId is not null) { c.LastOwnerId = c.OwnerId; c.OwnerId = null; }
                await core.OpenSession(c, "agent", "agent_claim_closed", user);
            }
            else await core.EnsureSession(c, "customer", "claim");
            if (!await core.Assign(c, user, $"{user.Name} đã nhận xử lý", "claim")) // người khác nhanh hơn
            {
                await tx.RollbackAsync();
                db.ChangeTracker.Clear();
                c = (await db.Conversations.FindAsync(cid))!;
                OpsLog.Event("conv.claim_conflict", c, null, user, LogLevel.Warning, new { owner = c.OwnerId, race = true });
                throw new ApiError(409, $"{(await db.UserNames()).Get(c.OwnerId) ?? "Nhân viên khác"} vừa nhận xử lý tương tác này");
            }
            c.SkipAgentId = null;
            if (c.Unread != 0) c.Unread = 0;
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            core.Poke.Send("conv");
            return await ConvOut(c, db);
        });

        api.MapPatch("/conversations/{cid:int}", async (int cid, JsonObject patch, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var user = await ctx.CurrentUser(db);
            var c = await GetConv(cid, user, db);
            var mine = c.OwnerId == user.Id;
            static int? IntOrNull(JsonNode? v) => Truthy(v) ? int.Parse(v!.ToString()) : null;
            if (patch.Has("owner_id"))
            {
                if (!(user.SeesAll() || mine)) throw ApiError.Forbidden("Chỉ quản lý hoặc người đang xử lý được chuyển tương tác");
                var target = IntOrNull(patch["owner_id"]);
                if (target is int tg && await db.Users.FindAsync(tg) is null) throw ApiError.Bad("Nhân viên không tồn tại");
                await core.SetOwner(c, target, user);
                if (target is null) c.SkipAgentId = mine ? user.Id : null;
            }
            if (patch.Has("team_id"))
            {
                c.TeamId = IntOrNull(patch["team_id"]);
                var tn = (await db.TeamNames()).Get(c.TeamId) ?? "không nhóm";
                core.SysNote(c, $"{user.Name} chuyển sang nhóm {tn}");
                if (Truthy(patch["requeue"]) && c.OwnerId is not null) await core.Requeue(c, "Đưa về hàng đợi để phân bổ trong nhóm mới");
            }
            if (patch.Has("priority")) c.Priority = Math.Max(0, Math.Min(3, int.Parse(patch["priority"]!.ToString())));
            if (patch.Has("vip"))
            {
                c.Vip = Truthy(patch["vip"]);
                OmniCore.SetSla(c, await RoutingCfg.Load(db));
            }
            if (patch.Has("skill")) c.Skill = Str(patch["skill"]).Trim().NullIfEmpty();
            if (patch.Has("tags")) c.Tags = Str(patch["tags"]).Trim().Trunc(400).NullIfEmpty();
            IDbContextTransactionHolder? tx = null;
            if (patch.Has("status"))
            {
                var st = Str(patch["status"]);
                if (st == "closed")
                {
                    await CanClose(c, user, db);
                    tx = new(await db.Database.BeginTransactionAsync());
                    try
                    {
                        await core.CloseCase(c, user, patch.Str("category"), patch.Str("result"), patch.Str("note"), patch.Bool("send_survey"));
                    }
                    catch (CaseError) { await tx.Tx.RollbackAsync(); db.ChangeTracker.Clear(); throw; }
                }
                else if (st == "open" && c.Status == "closed")
                {
                    c.Status = "open";
                    await core.OpenSession(c, "agent", "agent_reopen", user);
                    core.SysNote(c, $"{user.Name} mở lại tương tác");
                }
            }
            if (Truthy(patch["name"])) c.Name = Str(patch["name"]).Trunc(200);
            if (patch.Has("customer_id"))
            {
                var v = IntOrNull(patch["customer_id"]);
                if (v is int x) user.CheckAccess(await db.Customers.FindAsync(x));
                c.CustomerId = v;
            }
            if (patch.Has("lead_id"))
            {
                var v = IntOrNull(patch["lead_id"]);
                if (v is int x) user.CheckAccess(await db.Leads.FindAsync(x));
                c.LeadId = v;
            }
            await db.SaveChangesAsync();
            if (tx is not null) { await tx.Tx.CommitAsync(); await tx.Tx.DisposeAsync(); }
            if (c.OwnerId is null)
            {
                await core.Dispatch();
                await db.SaveChangesAsync();
            }
            core.Poke.Send("conv");
            return await ConvOut(c, db);
        });

        api.MapPost("/conversations/{cid:int}/lead", async (int cid, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var user = await ctx.CurrentUser(db);
            var c = await GetConv(cid, user, db);
            if (c.LeadId is not null) throw ApiError.Bad("Hội thoại đã gắn với khách tiềm năng");
            var first = await db.Messages.Where(m => m.ConversationId == cid && m.Direction == "in").OrderBy(m => m.Id).FirstOrDefaultAsync();
            var label = Labels.Of(c.Channel);
            var lead = new Lead { Name = c.Name.NullIfEmpty() ?? "Khách nhắn tin", Source = label, Need = first?.Text, OwnerId = c.OwnerId ?? user.Id, CreatedAt = Clock.Now };
            db.Leads.Add(lead);
            await db.SaveChangesAsync();
            c.LeadId = lead.Id;
            db.Activities.Add(new Activity { Kind = "system", Content = $"{user.Name} tạo khách tiềm năng từ hội thoại {label}", RelatedType = "lead", RelatedId = lead.Id, UserId = user.Id, CreatedAt = Clock.Now });
            await db.SaveChangesAsync();
            return new { lead_id = lead.Id };
        });

        api.MapPost("/ai/reply/{cid:int}", async (int cid, HttpContext ctx, AppDb db, OmniCore core) =>
        {
            var user = await ctx.CurrentUser(db);
            var c = await GetConv(cid, user, db);
            var msgs = await db.Messages.AsNoTracking().Where(m => m.ConversationId == cid && (m.Direction == "in" || m.Direction == "out"))
                .OrderByDescending(m => m.Id).Take(30).ToListAsync();
            msgs.Reverse();
            var history = msgs.Select(m => new { tu = m.Direction == "in" ? "khach" : "nhan_vien", noi_dung = m.Text.NullIfEmpty() ?? "[đính kèm]" }).ToList();
            try { return new { text = await core.Ai.SuggestReply(new { khach = c.Name, kenh = c.Channel, hoi_thoai = history }) }; }
            catch (Omini.Shared.Ai.AiError e) { throw ApiError.Bad(e.Message); }
        });
    }

    sealed class IDbContextTransactionHolder(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction tx) { public Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction Tx { get; } = tx; }

    /// <summary>Python truthiness cho giá trị JSON.</summary>
    public static bool Truthy(JsonNode? v) => v switch
    {
        null => false,
        JsonValue x when x.GetValueKind() == JsonValueKind.True => true,
        JsonValue x when x.GetValueKind() == JsonValueKind.False => false,
        JsonValue x when x.GetValueKind() == JsonValueKind.Number => x.GetValue<double>() != 0,
        JsonValue x when x.GetValueKind() == JsonValueKind.String => x.GetValue<string>() != "",
        JsonArray a => a.Count > 0,
        JsonObject o => o.Count > 0,
        _ => false,
    };

    static string Str(JsonNode? v) => v is null ? "" : v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : v.ToJsonString();

    public static async Task<List<Upload>> MyUploads(AppDb db, List<int>? ids, User user)
    {
        var ups = new List<Upload>();
        foreach (var i in (ids ?? []).Distinct())
        {
            var up = await db.Uploads.FindAsync(i);
            if (up is null || up.UploadedBy != user.Id) throw ApiError.Bad("Tệp đính kèm không hợp lệ, hãy tải lên lại");
            ups.Add(up);
        }
        return ups;
    }
}
