using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Omini.Conversations;
using Omini.Shared.Data;
using Omini.Shared.Domain;
using Omini.Shared.Logging;
using Omini.Shared.Web;

namespace Omini.Telephony;

/// <summary>/api/calls — lịch sử, cuộc gọi đang diễn ra (popup), gọi ra (click-to-call), ghi âm, báo cáo, cấu hình tổng đài & máy lẻ.</summary>
public static class CallsApi
{
    static readonly TimeSpan AmiTimeout = TimeSpan.FromSeconds(10);

    // ------------------------------------------------------------------ tiện ích
    static IQueryable<Call> Visible(AppDb db, User u) =>
        u.SeesAll() ? db.Calls : db.Calls.Where(c => c.AgentId == u.Id || c.CreatedBy == u.Id || (c.Direction == "in" && c.Result == "missed"));

    static (DateTime From, DateTime To) Range(string? dateFrom, string? dateTo, int defaultDays = 0)
    {
        static DateTime? D(string? s) => DateOnly.TryParse(s, out var d) ? d.ToDateTime(TimeOnly.MinValue) - Clock.Vn : null;
        var from = D(dateFrom) ?? Clock.VnMidnightUtc(defaultDays);
        var to = (D(dateTo) ?? Clock.VnMidnightUtc()) + TimeSpan.FromDays(1);
        return (from, to);
    }

    static async Task<JsonArray> Rows(AppDb db, List<Call> calls)
    {
        var names = await db.UserNames();
        var cids = calls.Where(c => c.CustomerId is not null).Select(c => c.CustomerId!.Value).Distinct().ToList();
        var lids = calls.Where(c => c.LeadId is not null).Select(c => c.LeadId!.Value).Distinct().ToList();
        var cust = await db.Customers.AsNoTracking().Where(c => cids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name);
        var leads = await db.Leads.AsNoTracking().Where(l => lids.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Name);
        var arr = new JsonArray();
        foreach (var c in calls)
        {
            var d = J.Obj(c);
            d.Remove("recording");
            d.Remove("linkedid");
            d["has_recording"] = !string.IsNullOrEmpty(c.Recording);
            d["agent_name"] = names.Get(c.AgentId);
            d["customer_name"] = cust.Get(c.CustomerId);
            d["lead_name"] = leads.Get(c.LeadId);
            d["contact_name"] = cust.Get(c.CustomerId) ?? leads.Get(c.LeadId) ?? c.CallerName;
            d["result_label"] = c.Result is null ? null : OmniCore.CallResults.GetValueOrDefault(c.Result, c.Result);
            arr.Add(d);
        }
        return arr;
    }

    /// <summary>Người dùng từ header Bearer, hoặc ?token= (thẻ &lt;audio&gt; không gửi được header).</summary>
    static async Task<User> UserOrToken(HttpContext ctx, AppDb db, string? token)
    {
        if (ctx.Request.Headers.Authorization.Count > 0 || string.IsNullOrEmpty(token)) return await ctx.CurrentUser(db);
        var uid = Jwt.Validate(token) ?? throw new ApiError(401, "Phiên đăng nhập hết hạn");
        return await db.Users.FirstOrDefaultAsync(u => u.Id == uid && u.Active) ?? throw new ApiError(401, "Tài khoản không hợp lệ");
    }

    static JsonObject Status(PbxCfg cfg)
    {
        JsonObject st;
        try { st = JsonNode.Parse(cfg.Get("pbx_status").NullIfEmpty() ?? "{}") as JsonObject ?? []; } catch (JsonException) { st = []; }
        st["configured"] = cfg.Configured;
        if (!cfg.Configured) { st["connected"] = false; st["error"] ??= cfg.Enabled ? "Chưa nhập đủ địa chỉ / tài khoản AMI" : "Chưa bật kết nối tổng đài"; }
        return st;
    }

    static string Mask(string? v) => string.IsNullOrEmpty(v) ? "" : v.Length > 8 ? "••••••" + v[^4..] : "••••";

    public static async Task<AmiConnection> Connect(PbxCfg cfg, bool events = false)
    {
        if (cfg.Host == "" || cfg.User == "" || cfg.Secret == "") throw new AmiException("Chưa nhập đủ địa chỉ, tài khoản và mật khẩu AMI");
        return await AmiConnection.Open(cfg.Host, cfg.Port, cfg.User, cfg.Secret, events, AmiTimeout);
    }

    /// <summary>Gọi ra qua AMI Originate: máy lẻ của nhân viên đổ chuông trước, nhấc máy thì tổng đài nối tới khách.</summary>
    public static async Task<(Call Call, string Extension)> Dial(AppDb db, OmniCore core, Poke poke, User u, string? rawPhone, int? customerId = null, int? leadId = null, int? convId = null)
    {
        var cfg = await PbxCfg.Load(db);
        if (!cfg.Configured) throw ApiError.Bad("Chưa kết nối tổng đài (Kênh kết nối → Tổng đài)");
        var ext = await db.PbxExtensions.AsNoTracking().FirstOrDefaultAsync(e => e.UserId == u.Id)
                  ?? throw ApiError.Bad("Bạn chưa được gán máy lẻ — nhờ quản trị viên gán trong Kênh kết nối → Tổng đài");
        var raw = rawPhone;
        var phone = cfg.NormPhone(raw);
        if (phone is null || PbxCfg.Digits(phone).Length < 3) throw new ApiError(422, "phone: Số điện thoại không hợp lệ");
        var call = new Call
        {
            Linkedid = $"omini-{Guid.NewGuid():N}", Direction = "out", State = "dialing", Phone = phone, Extension = ext.Extension,
            AgentId = u.Id, CreatedBy = u.Id, StartedAt = Clock.Now,
            CustomerId = customerId, LeadId = leadId, ConversationId = convId,
        };
        if (call.CustomerId is null && call.LeadId is null)
        {
            var (cu, ld, conv) = await core.FindByPhone(phone);
            call.CustomerId = cu?.Id; call.LeadId = cu is null ? ld?.Id : null; call.ConversationId ??= conv?.Id;
        }
        db.Calls.Add(call);
        await db.SaveChangesAsync();
        var name = (call.CustomerId is int ci ? (await db.Customers.FindAsync(ci))?.Name : call.LeadId is int li ? (await db.Leads.FindAsync(li))?.Name : null) ?? phone;
        try
        {
            await using var ami = await Connect(cfg);
            var r = await ami.Send(new()
            {
                ["Action"] = "Originate", ["Channel"] = cfg.OriginateChannel(ext.Extension), ["Context"] = cfg.Get("pbx_context").NullIfEmpty() ?? "from-internal",
                ["Exten"] = cfg.DialNumber(phone), ["Priority"] = "1", ["CallerID"] = $"\"{name.Replace("\"", "")}\" <{phone}>",
                ["Timeout"] = "30000", ["Async"] = "true", ["ChannelId"] = call.Linkedid, ["Variable"] = $"OMINI_CALL={call.Id}",
            }, AmiTimeout);
            if (!r.Ok) throw new AmiException(r.Get("Message") ?? "Tổng đài từ chối lệnh gọi");
            OpsLog.Agent("call.dial", u, kv: new { call = call.Id, phone, ext = ext.Extension });
        }
        catch (AmiException e)
        {
            call.State = "ended"; call.Result = "failed"; call.EndedAt = Clock.Now; call.Note = e.Message.Trunc(500); call.UpdatedAt = Clock.Now;
            await db.SaveChangesAsync();
            OpsLog.Agent("call.dial", u, LogLevel.Error, new { call = call.Id, phone, ext = ext.Extension, error = e.Message });
            throw ApiError.Bad($"Không gọi được: {e.Message}");
        }
        poke.Send("call");
        return (call, ext.Extension);
    }

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/calls");

        // ============================================================ lịch sử
        g.MapGet("", async (HttpContext ctx, AppDb db, string? direction, string? result, int? agent_id, string? q,
            string? date_from, string? date_to, int? page, int? size) =>
        {
            var u = await ctx.CurrentUser(db);
            var query = Visible(db, u).AsNoTracking().Where(c => c.Direction != "internal");
            if (direction is "in" or "out") query = query.Where(c => c.Direction == direction);
            if (result == "live") query = query.Where(c => c.State != "ended");
            else if (!string.IsNullOrEmpty(result)) query = query.Where(c => c.Result == result);
            if (agent_id is int aid) query = query.Where(c => c.AgentId == aid);
            if (!string.IsNullOrEmpty(date_from) || !string.IsNullOrEmpty(date_to))
            {
                var (f, t) = Range(date_from, date_to, 30);
                query = query.Where(c => c.StartedAt >= f && c.StartedAt < t);
            }
            if (!string.IsNullOrWhiteSpace(q))
            {
                var tail = OmniCore.PhoneTail(q);
                var like = $"%{q.Trim()}%";
                var cids = db.Customers.Where(c => EF.Functions.ILike(c.Name, like)).Select(c => (int?)c.Id);
                var lids = db.Leads.Where(l => EF.Functions.ILike(l.Name, like)).Select(l => (int?)l.Id);
                query = tail.Length >= 3
                    ? query.Where(c => c.Phone != null && c.Phone.Contains(tail))
                    : query.Where(c => (c.CallerName != null && EF.Functions.ILike(c.CallerName, like)) || cids.Contains(c.CustomerId) || lids.Contains(c.LeadId));
            }
            var total = await query.CountAsync();
            var sz = Math.Clamp(size ?? 50, 1, 200);
            var pg = Math.Max(page ?? 1, 1);
            var items = await query.OrderByDescending(c => c.StartedAt).ThenByDescending(c => c.Id).Skip((pg - 1) * sz).Take(sz).ToListAsync();
            return Results.Json(new { items = await Rows(db, items), total, page = pg, size = sz }, J.Opts);
        });

        // ============================================================ cuộc gọi đang diễn ra của tôi (popup)
        g.MapGet("/live", async (HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            var ext = (await db.PbxExtensions.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == u.Id))?.Extension;
            var cut = Clock.Now - TimeSpan.FromHours(4);
            var live = await db.Calls.AsNoTracking().Where(c => c.State != "ended" && c.StartedAt > cut && c.Direction != "internal").ToListAsync();
            var mine = live.Where(c => c.AgentId == u.Id || c.CreatedBy == u.Id ||
                                       (ext is not null && c.AnsweredAt is null && (c.RingingExts ?? "").Split(',').Contains(ext))).ToList();
            var rows = await Rows(db, mine);
            var names = await db.UserNames();
            foreach (var r in rows.OfType<JsonObject>())
            {
                var phone = r["phone"]?.GetValue<string>();
                var id = r["id"]!.GetValue<int>();
                var tail = OmniCore.PhoneTail(phone);
                var prev = tail.Length >= 6 ? await db.Calls.AsNoTracking().Where(c => c.Id != id && c.State == "ended" && c.Phone != null && c.Phone.EndsWith(tail))
                    .OrderByDescending(c => c.StartedAt).Take(50).ToListAsync() : [];
                r["prev_calls"] = prev.Count;
                r["last_call_at"] = prev.FirstOrDefault()?.StartedAt is { } la ? J.Iso(la) : null;
                r["last_agent_name"] = names.Get(prev.FirstOrDefault(p => p.AgentId is not null)?.AgentId);
                if (r["customer_id"] is { } cid && await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == cid.GetValue<int>()) is { } cu)
                {
                    r["vip"] = cu.Vip; r["company"] = cu.Company; r["owner_name"] = names.Get(cu.OwnerId);
                }
                else if (r["lead_id"] is { } lid && await db.Leads.AsNoTracking().FirstOrDefaultAsync(l => l.Id == lid.GetValue<int>()) is { } ld)
                {
                    r["company"] = ld.Company; r["owner_name"] = names.Get(ld.OwnerId); r["lead_status"] = ld.Status;
                }
            }
            return Results.Json(new { items = rows, extension = ext }, J.Opts);
        });

        // ============================================================ tra cứu số: hồ sơ khách cho popup (gọi ra / softphone nhận cuộc gọi)
        g.MapGet("/lookup", async (HttpContext ctx, AppDb db, OmniCore core, string? phone) =>
        {
            await ctx.CurrentUser(db);
            var (cu, ld, conv) = await core.FindByPhone(phone);
            var names = await db.UserNames();
            var tail = OmniCore.PhoneTail(phone);
            var calls = tail.Length >= 6
                ? await db.Calls.AsNoTracking().Where(c => c.State == "ended" && c.Phone != null && c.Phone.EndsWith(tail)).OrderByDescending(c => c.StartedAt).Take(50).ToListAsync()
                : [];
            var (rt, rid) = cu is not null ? ("customer", cu.Id) : ld is not null ? ("lead", ld.Id) : ("", 0);
            var deals = cu is null ? [] : await db.Deals.AsNoTracking().Where(d => d.CustomerId == cu.Id && d.Stage != "won" && d.Stage != "lost")
                .OrderByDescending(d => d.UpdatedAt).ToListAsync();
            var tasks = rid == 0 ? [] : await db.Tasks.AsNoTracking().Where(t => t.RelatedType == rt && t.RelatedId == rid && !t.Done)
                .OrderBy(t => t.DueDate).Take(3).ToListAsync();
            var acts = rid == 0 ? [] : await db.Activities.AsNoTracking().Where(a => a.RelatedType == rt && a.RelatedId == rid)
                .OrderByDescending(a => a.CreatedAt).Take(3).ToListAsync();
            return Results.Json(new
            {
                phone, customer_id = cu?.Id, lead_id = cu is null ? ld?.Id : null, conversation_id = conv?.Id,
                name = cu?.Name ?? ld?.Name ?? conv?.Name, company = cu?.Company ?? ld?.Company, vip = cu?.Vip ?? false,
                email = cu?.Email ?? ld?.Email, address = cu?.Address, tags = cu?.Tags, note = cu?.Note ?? ld?.Need,
                source = cu?.Source ?? ld?.Source, lead_status = cu is null ? ld?.Status : null, score = cu is null ? ld?.Score : null,
                owner_name = names.Get(cu?.OwnerId ?? ld?.OwnerId),
                prev_calls = calls.Count, last_call_at = calls.FirstOrDefault()?.StartedAt is { } la ? J.Iso(la) : null,
                last_agent_name = names.Get(calls.FirstOrDefault(c => c.AgentId is not null)?.AgentId),
                recent_calls = calls.Take(4).Select(c => new
                {
                    c.Id, c.Direction, c.Result, result_label = OmniCore.CallResults.GetValueOrDefault(c.Result ?? "", ""),
                    started_at = J.Iso(c.StartedAt), talk_sec = c.TalkSec, agent_name = names.Get(c.AgentId), has_recording = c.Recording != null,
                }),
                open_deals = deals.Count, open_deals_value = deals.Sum(d => d.Value), deals = deals.Take(3).Select(d => new { d.Id, d.Title, d.Stage, d.Value }),
                tasks = tasks.Select(t => new { t.Id, t.Title, due_date = t.DueDate }),
                activities = acts.Select(a => new { a.Kind, a.Content, created_at = J.Iso(a.CreatedAt), user_name = names.Get(a.UserId) }),
                last_message = conv is null ? null : new { conv.Channel, text = conv.LastText, at = J.Iso(conv.LastMessageAt), conv.Status },
            }, J.Opts);
        });

        // ============================================================ gợi ý khi gõ số / tên trong ô gọi nhanh
        g.MapGet("/suggest", async (HttpContext ctx, AppDb db, string? q) =>
        {
            var u = await ctx.CurrentUser(db);
            q = (q ?? "").Trim();
            var digits = PbxCfg.Digits(q);
            var byPhone = digits.Length >= 3 && digits.Length * 2 >= q.Count(ch => !char.IsWhiteSpace(ch));
            if (byPhone && digits.StartsWith("84") && digits.Length >= 11) digits = "0" + digits[2..];
            if (byPhone && digits.StartsWith("0")) digits = digits[1..];   // so khớp cả 0901..., +84901...
            if (!byPhone && q.Length < 2) return Results.Json(new { items = Array.Empty<object>() }, J.Opts);
            var like = "%" + q.Replace("%", "").Replace("_", "") + "%";
            var all = u.SeesAll();
            var cus = await db.Customers.AsNoTracking()
                .Where(c => c.Phone != null && (all || c.OwnerId == null || c.OwnerId == u.Id))
                .Where(c => byPhone ? System.Text.RegularExpressions.Regex.Replace(c.Phone!, @"\D", "").Contains(digits) : EF.Functions.ILike(c.Name, like))
                .OrderByDescending(c => c.Vip).ThenBy(c => c.Name).Take(6)
                .Select(c => new { type = "customer", c.Id, c.Name, c.Phone, c.Company, c.Vip }).ToListAsync();
            var leads = await db.Leads.AsNoTracking()
                .Where(l => l.Phone != null && l.Status != "converted" && (all || l.OwnerId == null || l.OwnerId == u.Id))
                .Where(l => byPhone ? System.Text.RegularExpressions.Regex.Replace(l.Phone!, @"\D", "").Contains(digits) : EF.Functions.ILike(l.Name, like))
                .OrderByDescending(l => l.Id).Take(6)
                .Select(l => new { type = "lead", l.Id, l.Name, l.Phone, l.Company, Vip = false }).ToListAsync();
            return Results.Json(new { items = cus.Concat(leads).Take(8) }, J.Opts);
        });

        // ============================================================ cấu hình softphone của tôi
        g.MapGet("/me", async (HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            var cfg = await PbxCfg.Load(db);
            var x = await db.PbxExtensions.AsNoTracking().FirstOrDefaultAsync(e => e.UserId == u.Id);
            var st = Status(cfg);
            return Results.Json(new
            {
                enabled = cfg.Enabled, connected = st["connected"]?.GetValue<bool>() ?? false, extension = x?.Extension,
                webrtc = x is { Webrtc: true } && cfg.Get("pbx_wss_url") != "" && !string.IsNullOrEmpty(x.SipPassword),
                wss_url = cfg.Get("pbx_wss_url"), sip_domain = cfg.Get("pbx_sip_domain").NullIfEmpty() ?? cfg.Host,
                sip_password = x?.SipPassword, ice = cfg.Get("pbx_ice").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                popup = cfg.Get("pbx_popup") != "0", dial_prefix = cfg.Get("pbx_dial_prefix"), click_to_call = cfg.Configured && x is not null,
            }, J.Opts);
        });

        // ============================================================ gọi ra (click-to-call qua AMI Originate)
        g.MapPost("/dial", async (JsonObject body, HttpContext ctx, AppDb db, OmniCore core, Poke poke) =>
        {
            var u = await ctx.CurrentUser(db);
            var (call, ext) = await Dial(db, core, poke, u, body.Str("phone"), body.Int("customer_id"), body.Int("lead_id"), body.Int("conversation_id"));
            return Results.Json(new { id = call.Id, extension = ext, phone = call.Phone }, J.Opts);
        });

        // ============================================================ ghi chú cuộc gọi
        g.MapPatch("/{id:int}", async (int id, JsonObject body, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            var c = await Visible(db, u).FirstOrDefaultAsync(x => x.Id == id) ?? throw ApiError.NotFound();
            if (body.Has("note")) c.Note = body.Str("note")?.Trim().Trunc(500).NullIfEmpty();
            c.UpdatedAt = Clock.Now;
            await db.SaveChangesAsync();
            return Results.Json((await Rows(db, [c]))[0], J.Opts);
        });

        // ============================================================ nghe / tải ghi âm
        g.MapGet("/{id:int}/recording", async (int id, HttpContext ctx, AppDb db, IHttpClientFactory http, string? token, int? download) =>
        {
            var u = await UserOrToken(ctx, db, token);
            var c = await Visible(db, u).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) ?? throw ApiError.NotFound();
            if (string.IsNullOrEmpty(c.Recording)) throw ApiError.NotFound("Cuộc gọi không có ghi âm");
            var cfg = await PbxCfg.Load(db);
            var name = $"ghi-am-{c.Id}-{(c.StartedAt + Clock.Vn):yyyyMMdd-HHmm}";
            foreach (var rel in Recordings.Candidates(c))
            {
                var ext = Path.GetExtension(rel).ToLowerInvariant();
                var mime = Recordings.Mime(ext);
                if (Recordings.Local(rel) is { } path)
                    return Results.File(path, mime, download == 1 ? name + ext : null, enableRangeProcessing: true);
                var baseUrl = cfg.Get("pbx_recording_url").TrimEnd('/');
                if (baseUrl == "") continue;
                var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/{string.Join('/', rel.Split('/').Select(Uri.EscapeDataString))}");
                if (cfg.Get("pbx_recording_user") is { Length: > 0 } ru)
                    req.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{ru}:{cfg.Get("pbx_recording_pass")}")));
                var res = await http.CreateClient("ext").SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
                if (!res.IsSuccessStatusCode) { res.Dispose(); continue; }
                var bytes = await res.Content.ReadAsByteArrayAsync();
                res.Dispose();
                return Results.File(bytes, mime, download == 1 ? name + ext : null, enableRangeProcessing: true);
            }
            throw ApiError.NotFound("Không tìm thấy tệp ghi âm trên máy chủ (kiểm tra thư mục ghi âm / địa chỉ tải ghi âm trong cấu hình tổng đài)");
        });

        // ============================================================ báo cáo cuộc gọi
        g.MapGet("/report", async (HttpContext ctx, AppDb db, string? date_from, string? date_to, int? agent_id) =>
        {
            var u = await ctx.CurrentUser(db);
            var (from, to) = Range(date_from, date_to, 6);
            var q = db.Calls.AsNoTracking().Where(c => c.Direction != "internal" && c.State == "ended" && c.StartedAt >= from && c.StartedAt < to);
            if (!u.SeesAll()) q = q.Where(c => c.AgentId == u.Id);
            else if (agent_id is int aid) q = q.Where(c => c.AgentId == aid);
            var rows = await q.ToListAsync();
            var inb = rows.Where(c => c.Direction == "in").ToList();
            var outb = rows.Where(c => c.Direction == "out").ToList();
            var ansIn = inb.Where(c => c.Result == "answered").ToList();
            var answered = rows.Where(c => c.Result == "answered").ToList();
            var missed = inb.Where(c => c.Result == "missed").ToList();
            // gọi nhỡ đã được gọi lại / khách gọi lại và được nghe máy
            var later = await db.Calls.AsNoTracking().Where(c => c.Result == "answered" && c.StartedAt >= from && c.Phone != null).Select(c => new { c.Phone, c.StartedAt }).ToListAsync();
            var notBack = missed.Count(m => m.Phone is null || !later.Any(l => l.Phone == m.Phone && l.StartedAt > m.StartedAt));
            static int Avg(IEnumerable<int> xs) { var l = xs.ToList(); return l.Count == 0 ? 0 : (int)Math.Round(l.Average()); }
            static double? Pct(int a, int b) => b == 0 ? null : Math.Round(100.0 * a / b, 1);
            var names = await db.UserNames();
            var byAgent = answered.Concat(outb).Where(c => c.AgentId is not null).GroupBy(c => c.AgentId!.Value).Select(g2 =>
            {
                var l = g2.DistinctBy(c => c.Id).ToList();
                var talk = l.Where(c => c.Result == "answered").ToList();
                return new
                {
                    agent_id = g2.Key, agent_name = names.Get(g2.Key),
                    in_answered = l.Count(c => c.Direction == "in" && c.Result == "answered"),
                    out_total = l.Count(c => c.Direction == "out"), out_answered = l.Count(c => c.Direction == "out" && c.Result == "answered"),
                    talk_sec = talk.Sum(c => c.TalkSec), avg_talk_sec = Avg(talk.Select(c => c.TalkSec)),
                    avg_ring_sec = Avg(l.Where(c => c.Direction == "in" && c.Result == "answered").Select(c => c.RingSec)),
                };
            }).OrderByDescending(a => a.in_answered + a.out_answered).ToList();
            var byHour = Enumerable.Range(0, 24).Select(h => new
            {
                hour = h,
                inbound = inb.Count(c => (c.StartedAt + Clock.Vn).Hour == h),
                missed = missed.Count(c => (c.StartedAt + Clock.Vn).Hour == h),
                outbound = outb.Count(c => (c.StartedAt + Clock.Vn).Hour == h),
            }).ToList();
            var days = (int)Math.Ceiling((to - from).TotalDays);
            var byDay = Enumerable.Range(0, Math.Min(days, 366)).Select(i =>
            {
                var d0 = from + TimeSpan.FromDays(i); var d1 = d0 + TimeSpan.FromDays(1);
                bool In(Call c) => c.StartedAt >= d0 && c.StartedAt < d1;
                return new
                {
                    date = DateOnly.FromDateTime(d0 + Clock.Vn).ToString("yyyy-MM-dd"),
                    inbound = inb.Count(In), answered = ansIn.Count(In), missed = missed.Count(In), outbound = outb.Count(In),
                };
            }).ToList();
            return Results.Json(new
            {
                date_from = DateOnly.FromDateTime(from + Clock.Vn).ToString("yyyy-MM-dd"),
                date_to = DateOnly.FromDateTime(to + Clock.Vn - TimeSpan.FromDays(1)).ToString("yyyy-MM-dd"),
                kpi = new
                {
                    total = rows.Count, inbound = inb.Count, inbound_answered = ansIn.Count, missed = missed.Count, missed_not_called_back = notBack,
                    outbound = outb.Count, outbound_answered = outb.Count(c => c.Result == "answered"),
                    answer_rate = Pct(ansIn.Count, inb.Count), outbound_connect_rate = Pct(outb.Count(c => c.Result == "answered"), outb.Count),
                    avg_talk_sec = Avg(answered.Select(c => c.TalkSec)), total_talk_sec = answered.Sum(c => c.TalkSec),
                    avg_ring_sec = Avg(ansIn.Select(c => c.RingSec)), avg_missed_ring_sec = Avg(missed.Select(c => c.RingSec)),
                    recorded = rows.Count(c => !string.IsNullOrEmpty(c.Recording)),
                },
                by_agent = byAgent, by_hour = byHour, by_day = byDay,
            }, J.Opts);
        });

        // ============================================================ cấu hình tổng đài (admin)
        g.MapGet("/settings", async (HttpContext ctx, AppDb db) =>
        {
            await ctx.RequireAdmin(db);
            return Results.Json(await SettingsView(db, ctx), J.Opts);
        });

        g.MapPut("/settings", async (JsonObject data, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.RequireAdmin(db);
            foreach (var (k, v) in data)
            {
                var val = v is null ? null : v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>().Trim() : v.ToJsonString();
                if (v?.GetValueKind() is JsonValueKind.True or JsonValueKind.False) val = v.GetValue<bool>() ? "1" : "0";
                if (PbxCfg.Secrets.Contains(k))
                {
                    if (!string.IsNullOrEmpty(val) && !val.Contains("••")) await SettingsStore.Set(db, k, val);
                }
                else if (PbxCfg.Defaults.ContainsKey(k)) await SettingsStore.Set(db, k, val ?? "");
            }
            if (data["clear"] is JsonArray clear)
                foreach (var k in clear.Select(x => x?.ToString()))
                    if (k is not null && PbxCfg.Secrets.Contains(k)) await SettingsStore.Set(db, k, null);
            await SettingsStore.Set(db, "pbx_status", null); // bộ theo dõi sẽ ghi lại trạng thái mới
            await db.SaveChangesAsync();
            OpsLog.Agent("pbx.settings", u, kv: new { host = data.Str("pbx_ami_host"), enabled = data.Str("pbx_enabled") });
            return Results.Json(await SettingsView(db, ctx), J.Opts);
        });

        g.MapPost("/settings/test", async (HttpContext ctx, AppDb db) =>
        {
            await ctx.RequireAdmin(db);
            var cfg = await PbxCfg.Load(db);
            try
            {
                await using var ami = await Connect(cfg);
                var r = await ami.Send(new() { ["Action"] = "CoreSettings" }, AmiTimeout);
                var ver = r.Get("AsteriskVersion");
                return Results.Json(new { ok = true, name = ver is not null ? $"Asterisk {ver}" : ami.Banner, banner = ami.Banner }, J.Opts);
            }
            catch (AmiException e) { return Results.Json(new { ok = false, error = e.Message }, J.Opts); }
        });

        g.MapPut("/extensions/{userId:int}", async (int userId, JsonObject data, HttpContext ctx, AppDb db) =>
        {
            var admin = await ctx.RequireAdmin(db);
            if (await db.Users.FindAsync(userId) is null) throw ApiError.NotFound("Không tìm thấy người dùng");
            var ext = (data.Str("extension") ?? "").Trim();
            var row = await db.PbxExtensions.FindAsync(userId);
            if (ext == "")
            {
                if (row is not null) db.PbxExtensions.Remove(row);
            }
            else
            {
                if (!System.Text.RegularExpressions.Regex.IsMatch(ext, @"^[0-9A-Za-z_.]{1,20}$")) throw new ApiError(422, "extension: Máy lẻ chỉ gồm chữ số / chữ cái, tối đa 20 ký tự");
                if (await db.PbxExtensions.AnyAsync(x => x.Extension == ext && x.UserId != userId)) throw ApiError.Bad($"Máy lẻ {ext} đã gán cho người khác");
                if (row is null) { row = new PbxExtension { UserId = userId, Extension = ext }; db.PbxExtensions.Add(row); }
                row.Extension = ext;
                if (data.Has("webrtc")) row.Webrtc = data.Truthy("webrtc");
                var pw = data.Str("sip_password");
                if (!string.IsNullOrEmpty(pw) && !pw.Contains("••")) row.SipPassword = pw.Trunc(200);
                if (data["clear_password"] is not null && data.Truthy("clear_password")) row.SipPassword = null;
            }
            await db.SaveChangesAsync();
            OpsLog.Agent("pbx.extension", admin, kv: new { user = userId, ext });
            return Results.Json(await SettingsView(db, ctx), J.Opts);
        });
    }

    static async Task<JsonObject> SettingsView(AppDb db, HttpContext ctx)
    {
        var cfg = await PbxCfg.Load(db);
        var o = new JsonObject();
        foreach (var k in PbxCfg.Defaults.Keys) o[k] = cfg.Get(k);
        foreach (var k in PbxCfg.Secrets) o[k] = Mask(cfg.Get(k));
        o["status"] = Status(cfg);
        var exts = await db.PbxExtensions.AsNoTracking().ToDictionaryAsync(x => x.UserId);
        var users = await db.Users.AsNoTracking().Where(x => x.Active).OrderBy(x => x.Name).ToListAsync();
        o["extensions"] = new JsonArray(users.Select(x => (JsonNode)new JsonObject
        {
            ["user_id"] = x.Id, ["name"] = x.Name, ["email"] = x.Email, ["role"] = x.Role,
            ["extension"] = exts.GetValueOrDefault(x.Id)?.Extension, ["webrtc"] = exts.GetValueOrDefault(x.Id)?.Webrtc ?? true,
            ["sip_password"] = Mask(exts.GetValueOrDefault(x.Id)?.SipPassword),
        }).ToArray());
        o["recording_dir"] = Recordings.Dir;
        o["recording_dir_ok"] = Directory.Exists(Recordings.Dir) && Directory.EnumerateFileSystemEntries(Recordings.Dir).Any();
        var b = (Environment.GetEnvironmentVariable("PUBLIC_URL").NullIfEmpty() ?? $"{ctx.Request.Scheme}://{ctx.Request.Host}").TrimEnd('/');
        o["crm_origin"] = b;
        return o;
    }
}

/// <summary>Tìm tệp ghi âm: thư mục ghi âm gắn vào container (RECORDING_DIR, mặc định /recordings) hoặc tải qua HTTP từ tổng đài.</summary>
public static class Recordings
{
    public static string Dir { get; } = Path.GetFullPath(Environment.GetEnvironmentVariable("RECORDING_DIR").NullIfEmpty() ?? "/recordings");

    public static string Mime(string ext) => ext switch
    {
        ".mp3" => "audio/mpeg", ".ogg" => "audio/ogg", ".gsm" => "audio/x-gsm", ".m4a" => "audio/mp4", _ => "audio/wav",
    };

    /// <summary>Đường dẫn tương đối (năm/tháng/ngày/tệp) có thể của bản ghi — FreePBX lưu ở /var/spool/asterisk/monitor/YYYY/MM/DD/.</summary>
    public static IEnumerable<string> Candidates(Call c)
    {
        var p = c.Recording!.Replace('\\', '/');
        var rels = new List<string>();
        var i = p.IndexOf("/monitor/", StringComparison.Ordinal);
        if (i >= 0) rels.Add(p[(i + 9)..]);
        var file = p[(p.LastIndexOf('/') + 1)..];
        var local = c.StartedAt + Clock.Vn;
        rels.Add($"{local:yyyy}/{local:MM}/{local:dd}/{file}");
        rels.Add(file);
        if (!p.StartsWith('/') && p.Contains('/')) rels.Insert(0, p);
        foreach (var r in rels.Distinct())
        {
            if (r.Contains("..")) continue;
            if (Path.HasExtension(r) && Path.GetExtension(r).Length <= 5) yield return r;
            else foreach (var e in new[] { ".wav", ".WAV", ".mp3", ".gsm" }) yield return r + e;
        }
    }

    public static string? Local(string rel)
    {
        if (!Directory.Exists(Dir)) return null;
        var full = Path.GetFullPath(Path.Combine(Dir, rel));
        return full.StartsWith(Dir + Path.DirectorySeparatorChar, StringComparison.Ordinal) && File.Exists(full) ? full : null;
    }
}
