// channel-connector: webhook các kênh (Messenger/Fanpage, Zalo OA, WhatsApp, SMS), live chat website/app,
// trang khảo sát công khai và tiến trình nền (phân bổ định kỳ + lấy email IMAP).
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Omini.Channels;
using Omini.Conversations;
using Omini.Shared.Ai;
using Omini.Shared.Data;
using Omini.Shared.Domain;
using Omini.Shared.Files;
using Omini.Shared.Logging;
using Omini.Shared.Web;

var builder = WebApplication.CreateBuilder(args);
builder.AddOmini("channels");
builder.Services.AddScoped<AiClient>();
builder.Services.AddScoped<OmniCore>();
if (Environment.GetEnvironmentVariable("RUN_WORKER") != "0") builder.Services.AddHostedService<Worker>();
var app = builder.Build();

// CORS cho widget chat nhúng trên website khác / ứng dụng di động
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path.StartsWithSegments("/api/livechat"))
    {
        var h = ctx.Response.Headers;
        h.AccessControlAllowOrigin = "*";
        h.AccessControlAllowMethods = "GET, POST, OPTIONS";
        h.AccessControlAllowHeaders = "Content-Type, X-App-Key";
        h.AccessControlMaxAge = "86400";
        if (HttpMethods.IsOptions(ctx.Request.Method)) { ctx.Response.StatusCode = 200; return; }
    }
    await next();
});
app.UseOmini();
var api = app.MapGroup("/api");
var sf = app.Services.GetRequiredService<IServiceScopeFactory>();

// Xử lý webhook trong một phạm vi DB riêng: lỗi xử lý không làm hỏng phản hồi 200 cho nền tảng.
async Task Process(string handler, Func<OmniCore, Task> work)
{
    var sw = Stopwatch.StartNew();
    await using var scope = sf.CreateAsyncScope();
    var core = scope.ServiceProvider.GetRequiredService<OmniCore>();
    try
    {
        await work(core);
        await core.Db.SaveChangesAsync();
        core.Poke.Send("webhook");
        OpsLog.Hook("webhook.processed", kv: new { handler, ms = (int)sw.ElapsedMilliseconds });
    }
    catch (Exception e)
    {
        scope.ServiceProvider.GetRequiredService<ILogger<Program>>().LogError(e, "webhook processing failed");
        OpsLog.Hook("webhook.failed", LogLevel.Error, new { handler, error = $"{e.GetType().Name}: {e.Message}".Trunc(300) });
    }
}

static async Task<byte[]> Body(HttpRequest r)
{
    using var ms = new MemoryStream();
    await r.Body.CopyToAsync(ms);
    return ms.ToArray();
}

static JsonObject ParseObj(byte[] raw) =>
    JsonNode.Parse(raw) as JsonObject ?? throw new ApiError(422, "body: Input should be a valid dictionary");

// ================================================================= Messenger / Fanpage
api.MapGet("/webhooks/messenger", async (HttpContext ctx, AppDb db) => Verify(ctx, (await SettingsStore.All(db)).Get("fb_verify_token")));
api.MapGet("/webhooks/whatsapp", async (HttpContext ctx, AppDb db) => Verify(ctx, (await SettingsStore.All(db)).Get("wa_verify_token")));

static IResult Verify(HttpContext ctx, string? token)
{
    var q = ctx.Request.Query;
    if (q["hub.mode"] == "subscribe" && !string.IsNullOrEmpty(token) && AuthExt.SafeEquals(q["hub.verify_token"].ToString(), token))
        return Results.Text(q["hub.challenge"].ToString(), "text/plain; charset=utf-8");
    throw ApiError.Forbidden("Verify token không khớp");
}

api.MapPost("/webhooks/messenger", async (HttpContext ctx, AppDb db) =>
{
    var raw = await Body(ctx.Request);
    var secret = (await SettingsStore.All(db)).Get("fb_app_secret");
    if (string.IsNullOrEmpty(secret) || !OmniCore.VerifyMessenger(raw, ctx.Request.Headers["x-hub-signature-256"].ToString(), secret))
        throw ApiError.Forbidden("Chữ ký không hợp lệ");
    var body = ParseObj(raw);
    await Process("handle_messenger", core => core.HandleMessenger(body));
    return new { ok = true };
});

api.MapPost("/webhooks/zalo", async (HttpContext ctx, AppDb db) =>
{
    var raw = await Body(ctx.Request);
    var cfg = await SettingsStore.All(db);
    var (appId, secret) = (cfg.Get("zalo_app_id"), cfg.Get("zalo_oa_secret_key"));
    if (string.IsNullOrEmpty(secret) || string.IsNullOrEmpty(appId) ||
        !OmniCore.VerifyZalo(raw, ctx.Request.Headers["x-zevent-signature"].ToString(), appId, secret))
        throw ApiError.Forbidden("Chữ ký không hợp lệ");
    var body = ParseObj(raw);
    await Process("handle_zalo", core => core.HandleZalo(body));
    return new { ok = true };
});

api.MapPost("/webhooks/whatsapp", async (HttpContext ctx, AppDb db) =>
{
    var raw = await Body(ctx.Request);
    var cfg = await SettingsStore.All(db);
    var secret = cfg.Get("wa_app_secret").NullIfEmpty() ?? cfg.Get("fb_app_secret");
    if (string.IsNullOrEmpty(secret) || !OmniCore.VerifyMessenger(raw, ctx.Request.Headers["x-hub-signature-256"].ToString(), secret))
        throw ApiError.Forbidden("Chữ ký không hợp lệ");
    var body = ParseObj(raw);
    await Process("handle_whatsapp", core => core.HandleWhatsapp(body));
    return new { ok = true };
});

// ================================================================= SMS (Twilio hoặc cổng HTTP bất kỳ có khóa)
Task SmsIn(string frm, string text, string? mid) => Process("_sms_in", async core =>
{
    var local = OmniCore.PhoneLocal(frm).NullIfEmpty() ?? frm;
    await core.Ingest("sms", local, text, [], mid, null, name: local, contact: local);
});

api.MapPost("/webhooks/sms", async (HttpContext ctx, AppDb db, string? key) =>
{
    var cfg = await SettingsStore.All(db);
    var p = new Dictionary<string, string>();
    if (ctx.Request.ContentType?.Contains("json") == true)
    {
        if (JsonNode.Parse(await Body(ctx.Request)) is JsonObject o)
            foreach (var (k, v) in o) if (v is not null) p[k] = AdminStr(v);
    }
    else if (ctx.Request.HasFormContentType)
        foreach (var (k, v) in await ctx.Request.ReadFormAsync()) p[k] = v.ToString();

    if (cfg.Get("sms_provider") == "twilio" && p.ContainsKey("From"))
    {
        var b = (Environment.GetEnvironmentVariable("PUBLIC_URL").NullIfEmpty() ?? $"{ctx.Request.Scheme}://{ctx.Request.Host}").TrimEnd('/');
        var url = b + ctx.Request.Path + ctx.Request.QueryString;
        var token = cfg.Get("sms_twilio_token");
        if (string.IsNullOrEmpty(token) || !OmniCore.VerifyTwilio(url, p, ctx.Request.Headers["x-twilio-signature"].ToString(), token))
            throw ApiError.Forbidden("Chữ ký Twilio không hợp lệ");
        await SmsIn(p.GetValueOrDefault("From", ""), p.GetValueOrDefault("Body", ""), p.GetValueOrDefault("MessageSid"));
        return Results.Text("<?xml version=\"1.0\" encoding=\"UTF-8\"?><Response></Response>", "application/xml");
    }
    var inKey = cfg.Get("sms_inbound_key");
    if (string.IsNullOrEmpty(inKey) || !AuthExt.SafeEquals(key ?? "", inKey)) throw ApiError.Forbidden("Sai khóa nhận SMS");
    string First(params string[] ks) => ks.Select(k => p.GetValueOrDefault(k)).FirstOrDefault(v => !string.IsNullOrEmpty(v)) ?? "";
    var frm = First("from", "phone", "sender");
    var text = First("text", "message", "content");
    if (frm == "") throw ApiError.Bad("Thiếu số điện thoại người gửi (from)");
    await SmsIn(frm, text, First("id").NullIfEmpty());
    return Results.Json(new { ok = true });
});

static string AdminStr(JsonNode v) => v.GetValueKind() == System.Text.Json.JsonValueKind.String ? v.GetValue<string>() : v.ToJsonString();

// ================================================================= live chat (widget website) & chat trong app
static string ChatToken(string channel, string vid) =>
    Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Jwt.SecretKey), Encoding.UTF8.GetBytes($"{channel}:{vid}"))).ToLowerInvariant()[..40];

static async Task<Dictionary<string, string?>> ChatAuth(AppDb db, string channel, string? key, string? appKey)
{
    var cfg = await SettingsStore.All(db);
    if (channel == "web")
    {
        if (cfg.Get("livechat_enabled") != "1" || string.IsNullOrEmpty(cfg.Get("livechat_key")) || !AuthExt.SafeEquals(key ?? "", cfg.Get("livechat_key")))
            throw ApiError.Forbidden("Chat trực tuyến chưa bật hoặc sai mã nhúng");
    }
    else if (channel == "app")
    {
        if (cfg.Get("app_chat_enabled") != "1" || string.IsNullOrEmpty(cfg.Get("app_chat_key")) || !AuthExt.SafeEquals(appKey ?? "", cfg.Get("app_chat_key")))
            throw ApiError.Forbidden("Sai khóa ứng dụng (X-App-Key)");
    }
    else throw ApiError.NotFound("Not Found");
    return cfg;
}

static async Task<bool> Online(AppDb db) =>
    RoutingCfg.InBusinessHours(await RoutingCfg.Load(db)) && await db.Users.AnyAsync(u => u.Active && u.AcceptChats && u.Presence == "online");

static async Task<Conversation?> ChatConv(AppDb db, string channel, string vid, string token)
{
    if (!AuthExt.SafeEquals(token, ChatToken(channel, vid))) throw ApiError.Forbidden("Phiên chat không hợp lệ");
    return await db.Conversations.FirstOrDefaultAsync(c => c.Channel == channel && c.ExternalUserId == vid);
}

static string VisitorName(string channel, string vid) => $"Khách {(channel == "web" ? "website" : "ứng dụng")} #{(vid.Length > 4 ? vid[^4..] : vid)}";

api.MapPost("/livechat/session", async (ChatStartIn data, HttpContext ctx, AppDb db, OmniCore core) =>
{
    data.Check();
    var channel = data.Channel ?? "web";
    var cfg = await ChatAuth(db, channel, data.Key, ctx.Request.Headers["x-app-key"].FirstOrDefault());
    var vid = data.VisitorId.NullIfEmpty() ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
    var conv = await db.Conversations.FirstOrDefaultAsync(c => c.Channel == channel && c.ExternalUserId == vid);
    var contact = (data.Phone ?? "").Trim().NullIfEmpty() ?? (data.Email ?? "").Trim().ToLowerInvariant().NullIfEmpty();
    if (conv is not null && (!string.IsNullOrEmpty(data.Name) || contact is not null))
    {
        if (!string.IsNullOrEmpty(data.Name)) conv.Name = data.Name.Trunc(200);
        if (contact is not null)
        {
            conv.Contact = contact;
            await core.LinkCustomer(conv, contact);
            if (conv.LeadId is int lid && await db.Leads.FindAsync(lid) is { } ld)
            {
                ld.Phone = ld.Phone.NullIfEmpty() ?? data.Phone.NullIfEmpty();
                ld.Email = ld.Email.NullIfEmpty() ?? data.Email.NullIfEmpty();
                ld.Name = data.Name.NullIfEmpty() ?? ld.Name;
            }
        }
        await db.SaveChangesAsync();
    }
    return new
    {
        visitor_id = vid, token = ChatToken(channel, vid), online = await Online(db),
        title = cfg.Get("livechat_title").NullIfEmpty() ?? "Hỗ trợ trực tuyến", color = cfg.Get("livechat_color").NullIfEmpty() ?? "#4f46e5",
        welcome = cfg.Get("livechat_welcome").NullIfEmpty() ?? "Xin chào 👋 Chúng tôi có thể giúp gì cho anh/chị?",
        ask_info = (cfg.Get("livechat_ask_info") ?? "1") == "1", has_conversation = conv is not null,
        name = conv is not null && !(conv.Name ?? "").StartsWith("Khách ") ? conv.Name : null,
    };
});

api.MapPost("/livechat/messages", async (ChatMsgIn data, HttpContext ctx, AppDb db, OmniCore core) =>
{
    data.Check();
    var channel = data.Channel ?? "web";
    await ChatConv(db, channel, data.VisitorId!, data.Token!);
    var page = ctx.Request.Headers.Referer.ToString().NullIfEmpty();
    var m = await core.Ingest(channel, data.VisitorId!, data.Text, [], null, null, name: VisitorName(channel, data.VisitorId!));
    await db.SaveChangesAsync();
    if (page is not null && m is not null && await db.Conversations.FindAsync(m.ConversationId) is { } conv && string.IsNullOrEmpty(conv.Subject))
    {
        conv.Subject = page.Trunc(300);
        await db.SaveChangesAsync();
    }
    return new { ok = true, id = m?.Id };
});

api.MapGet("/livechat/messages", async (string visitor_id, string token, string? channel, int? after, AppDb db) =>
{
    var ch = string.IsNullOrEmpty(channel) ? "web" : channel;
    var conv = await ChatConv(db, ch, visitor_id, token);
    if (conv is null) return Results.Json(new { messages = Array.Empty<object>(), online = await Online(db) }, J.Opts);
    var names = await db.UserNames();
    var aft = after ?? 0;
    var rows = await db.Messages.AsNoTracking()
        .Where(m => m.ConversationId == conv.Id && m.Id > aft && (m.Direction == "in" || m.Direction == "out") && m.Status == "ok")
        .OrderBy(m => m.Id).Take(200).ToListAsync();
    var svs = await db.Surveys.AsNoTracking().Where(v => v.ConversationId == conv.Id).ToDictionaryAsync(v => v.Token, v => v.Score);
    JsonArray Atts(Message m)
    {
        var outp = new JsonArray();
        foreach (var a in Dicts.Atts(m.Attachments).OfType<JsonObject>())
        {
            if (a.Str("type") == "survey")
                outp.Add(new JsonObject { ["type"] = "survey", ["token"] = a.Str("token"), ["score"] = a.Str("token") is { } t ? svs.GetValueOrDefault(t) : null });
            else if (a.Truthy("upload_id") || (a.Str("url") ?? "").StartsWith("/files/"))
            {
                var o = new JsonObject();
                foreach (var k in new[] { "type", "kind", "url", "name", "size", "mime" }) o[k] = a[k]?.DeepClone();
                outp.Add(o);
            }
        }
        return outp;
    }
    return Results.Json(new
    {
        messages = rows.Select(m => new
        {
            id = m.Id, from = m.Direction == "in" ? "me" : "agent", text = m.Text, attachments = Atts(m),
            agent = names.Get(m.SenderUserId) ?? "Hỗ trợ viên", at = m.CreatedAt,
        }).ToList(),
        agent = names.Get(conv.OwnerId), online = await Online(db),
    }, J.Opts);
});

api.MapPost("/livechat/upload", async (HttpContext ctx, AppDb db, OmniCore core) =>
{
    if (!ctx.Request.HasFormContentType) throw new ApiError(422, "file: Field required");
    var form = await ctx.Request.ReadFormAsync();
    var channel = form["channel"].ToString().NullIfEmpty() ?? "web";
    var vid = V.Req(form.ContainsKey("visitor_id") ? form["visitor_id"].ToString() : null, "visitor_id", 0, 80);
    var token = V.Req(form.ContainsKey("token") ? form["token"].ToString() : null, "token", 0, 80);
    var text = V.Opt(form["text"].ToString(), "text", 1000) ?? "";
    var file = form.Files["file"] ?? throw new ApiError(422, "file: Field required");
    if (channel is not ("web" or "app")) throw ApiError.Bad("Kênh không hợp lệ");
    using var ms = new MemoryStream();
    await file.CopyToAsync(ms);
    await ChatConv(db, channel, vid, token);
    try
    {
        var up = await FileStore.Save(db, ms.ToArray(), file.FileName, file.ContentType, source: "customer", folder: FileStore.Folder("customer", channel));
        var att = FileStore.Att(up);
        var m = await core.Ingest(channel, vid, text.Trim().NullIfEmpty(), [new InAtt(null, null, Ready: att)], null, null, name: VisitorName(channel, vid));
        await db.SaveChangesAsync();
        return new { ok = true, id = m?.Id };
    }
    catch (FileError e) { throw ApiError.Bad(e.Message); }
});

api.MapPost("/livechat/survey", async (ChatSurveyIn data, AppDb db, OmniCore core) =>
{
    data.Check();
    var conv = await ChatConv(db, data.Channel ?? "web", data.VisitorId!, data.Token!);
    var sv = await db.Surveys.FirstOrDefaultAsync(s => s.Token == data.Survey);
    if (conv is null || sv is null || sv.ConversationId != conv.Id) throw ApiError.NotFound("Không tìm thấy khảo sát");
    await core.AnswerSurvey(data.Survey!, data.Score!.Value, data.Comment, "widget");
    await db.SaveChangesAsync();
    core.Poke.Send("survey");
    return new { ok = true };
});

// ================================================================= khảo sát qua đường link (trang /survey/{token})
api.MapPost("/survey/{token}", async (string token, SurveyIn data, AppDb db, OmniCore core) =>
{
    V.Range(data.Score ?? 0, "score", 1, 5);
    V.Opt(data.Comment, "comment", 2000);
    var sv = await core.AnswerSurvey(token, data.Score!.Value, data.Comment, "link");
    await db.SaveChangesAsync();
    core.Poke.Send("survey");
    return new { ok = true, score = sv.Score };
});

api.MapGet("/survey/{token}", async (string token, AppDb db) =>
{
    var sv = await db.Surveys.AsNoTracking().FirstOrDefaultAsync(s => s.Token == token) ?? throw ApiError.NotFound("Không tìm thấy khảo sát");
    var agent = sv.AgentId is int aid ? await db.Users.FindAsync(aid) : null;
    var cfg = await SettingsStore.All(db);
    return new
    {
        agent = agent?.Name, score = sv.Score, comment = sv.Comment,
        brand = cfg.Get("livechat_title").NullIfEmpty() ?? "OMINI-CRM", color = cfg.Get("livechat_color").NullIfEmpty() ?? "#4f46e5",
    };
});

app.Run();

namespace Omini.Channels
{
    public record ChatStartIn(string? Channel = "web", string? Key = null, string? VisitorId = null, string? Name = null, string? Phone = null, string? Email = null, string? Page = null)
    {
        public void Check()
        {
            V.Pattern(V.Req(Channel, "channel", 0), "channel", "^(web|app)$");
            V.Pattern(V.Opt(VisitorId, "visitor_id", 80), "visitor_id", @"^[\w\-]+$");
            V.Opt(Name, "name", 200); V.Opt(Phone, "phone", 50); V.Opt(Email, "email", 200); V.Opt(Page, "page", 500);
        }
    }

    public record ChatMsgIn(string? Channel = "web", string? VisitorId = null, string? Token = null, string? Text = null)
    {
        public void Check()
        {
            V.Pattern(V.Req(Channel, "channel", 0), "channel", "^(web|app)$");
            V.Req(VisitorId, "visitor_id", 0, 80); V.Req(Token, "token", 0, 80); V.Req(Text, "text", 1, 4000);
        }
    }

    public record ChatSurveyIn(string? Channel = "web", string? VisitorId = null, string? Token = null, string? Survey = null, int? Score = null, string? Comment = null)
    {
        public void Check()
        {
            V.Pattern(V.Req(Channel, "channel", 0), "channel", "^(web|app)$");
            V.Req(VisitorId, "visitor_id", 0, 80); V.Req(Token, "token", 0, 80); V.Req(Survey, "survey", 0, 40);
            if (Score is null) throw new ApiError(422, "score: Field required");
            V.Range(Score.Value, "score", 1, 5);
            V.Opt(Comment, "comment", 2000);
        }
    }

    public record SurveyIn(int? Score, string? Comment);
}
