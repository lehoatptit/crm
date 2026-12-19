using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MailKit.Net.Imap;
using MailKit.Net.Smtp;
using MailKit.Search;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MimeKit;
using Omini.Shared.Data;
using Omini.Shared.Domain;
using Omini.Shared.Files;
using Omini.Shared.Logging;
using Omini.Shared.Web;

namespace Omini.Conversations;

public class ChannelError(string msg) : Exception(msg);

/// <summary>Kết nối kênh: Zalo OA, Messenger, WhatsApp Cloud API, Email (SMTP/IMAP), SMS (Twilio / HTTP) — channels.py.</summary>
public partial class OmniCore
{
    public static string FbGraph => Environment.GetEnvironmentVariable("FB_GRAPH_URL") ?? "https://graph.facebook.com/v21.0";
    public static string ZaloApi => Environment.GetEnvironmentVariable("ZALO_API_URL") ?? "https://openapi.zalo.me";
    public static string ZaloOauth => Environment.GetEnvironmentVariable("ZALO_OAUTH_URL") ?? "https://oauth.zaloapp.com/v4/oa/access_token";
    public static string TwilioApi => Environment.GetEnvironmentVariable("TWILIO_API_URL") ?? "https://api.twilio.com/2010-04-01";

    public static readonly HashSet<string> SecretKeys = ["zalo_app_secret", "zalo_oa_secret_key", "zalo_access_token", "zalo_refresh_token",
        "fb_page_token", "fb_app_secret", "wa_token", "wa_app_secret", "smtp_pass", "imap_pass",
        "sms_twilio_token", "sms_http_token", "app_chat_key", "ai_api_key"];
    public static readonly HashSet<string> PublicKeys = ["zalo_app_id", "fb_verify_token", "auto_create_lead",
        "wa_phone_id", "wa_verify_token",
        "email_address", "email_from_name", "email_signature", "smtp_host", "smtp_port", "smtp_user",
        "smtp_security", "imap_host", "imap_port", "imap_user", "email_enabled",
        "sms_provider", "sms_twilio_sid", "sms_from", "sms_http_url", "sms_inbound_key",
        "livechat_enabled", "livechat_key", "livechat_title", "livechat_color", "livechat_welcome",
        "livechat_ask_info", "app_chat_enabled", "ai_model", "ai_enabled"];

    Dictionary<string, string?>? _settings;
    public async Task<Dictionary<string, string?>> Settings(bool fresh = false)
    {
        if (_settings is null || fresh) _settings = await SettingsStore.All(db);
        return _settings;
    }

    public async Task SetSetting(string key, string? value)
    {
        await SettingsStore.Set(db, key, value);
        if (_settings is not null) _settings[key] = value;
    }

    static string Mask(string? v) => string.IsNullOrEmpty(v) ? "" : v.Length > 8 ? "••••••" + v[^4..] : "••••";

    public async Task<Dictionary<string, object?>> PublicView()
    {
        var cfg = await Settings(true);
        var o = new Dictionary<string, object?>();
        foreach (var k in PublicKeys) o[k] = cfg.Get(k) ?? "";
        foreach (var k in SecretKeys) o[k] = Mask(cfg.Get(k));
        bool Has(string k) => !string.IsNullOrEmpty(cfg.Get(k));
        o["auto_create_lead"] = cfg.Get("auto_create_lead") ?? "1";
        o["zalo_token_expires"] = cfg.Get("zalo_token_expires") ?? "";
        o["zalo_ready"] = Has("zalo_access_token") && Has("zalo_oa_secret_key") && Has("zalo_app_id");
        o["messenger_ready"] = (Has("fb_page_token") || await db.FbPages.AnyAsync(x => x.Active)) && Has("fb_app_secret") && Has("fb_verify_token");
        o["fb_pages"] = await db.FbPages.CountAsync(x => x.Active);
        o["whatsapp_ready"] = Has("wa_phone_id") && Has("wa_token") && Has("wa_verify_token") && (Has("wa_app_secret") || Has("fb_app_secret"));
        o["email_ready"] = cfg.Get("email_enabled") == "1" && Has("smtp_host") && Has("email_address");
        o["sms_ready"] = (cfg.Get("sms_provider") == "twilio" && Has("sms_twilio_sid") && Has("sms_twilio_token")) || (cfg.Get("sms_provider") == "http" && Has("sms_http_url"));
        o["web_ready"] = cfg.Get("livechat_enabled") == "1" && Has("livechat_key");
        o["app_ready"] = cfg.Get("app_chat_enabled") == "1" && Has("app_chat_key");
        o["ai_ready"] = await ai.Enabled();
        o["ai_source"] = await ai.Source();
        o["ai_model"] = cfg.Get("ai_model").NullIfEmpty() ?? Omini.Shared.Ai.AiClient.DefaultModel;
        o["ai_enabled"] = cfg.Get("ai_enabled").NullIfEmpty() ?? "1";
        o["ai_models"] = Omini.Shared.Ai.AiClient.Models;
        return o;
    }

    // ---------------------------------------------------------------- chữ ký webhook
    public static bool VerifyMessenger(byte[] raw, string header, string appSecret)
    {
        if (!header.StartsWith("sha256=")) return false;
        var expected = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(appSecret), raw)).ToLowerInvariant();
        return AuthExt.SafeEquals(header[7..], expected);
    }

    /// <summary>X-ZEvent-Signature: mac=sha256(appId + rawBody + timestamp + OASecretKey).</summary>
    public static bool VerifyZalo(byte[] raw, string header, string appId, string oaSecret)
    {
        string ts;
        try
        {
            var n = JsonNode.Parse(raw)?.AsObject();
            ts = n?["timestamp"] is { } t ? (t.GetValueKind() == JsonValueKind.String ? t.GetValue<string>() : t.ToJsonString()) : "";
        }
        catch (Exception) { return false; }
        var mac = header.StartsWith("mac=") ? header[4..] : header;
        var expected = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(appId + Encoding.UTF8.GetString(raw) + ts + oaSecret))).ToLowerInvariant();
        return AuthExt.SafeEquals(mac, expected);
    }

    public static bool VerifyTwilio(string url, IDictionary<string, string> p, string signature, string token)
    {
        var s = url + string.Concat(p.Keys.OrderBy(k => k, StringComparer.Ordinal).Select(k => k + p[k]));
        var expected = Convert.ToBase64String(HMACSHA1.HashData(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(s)));
        return AuthExt.SafeEquals(expected, signature ?? "");
    }

    // ---------------------------------------------------------------- HTTP
    HttpClient Http => http.CreateClient("ext");

    async Task<(int Status, JsonObject Data, string Raw)> Call(string channel, HttpMethod method, string url, HttpContent? content = null,
        Dictionary<string, string>? headers = null, int timeoutSec = 10)
    {
        using var req = new HttpRequestMessage(method, url) { Content = content };
        req.Options.Set(LoggedHandler.ChannelKey, channel);
        foreach (var (k, v) in headers ?? []) req.Headers.TryAddWithoutValidation(k, v);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSec));
        using var r = await Http.SendAsync(req, cts.Token);
        var raw = await r.Content.ReadAsStringAsync(cts.Token);
        JsonObject data = [];
        if (raw.Length > 0) { try { data = JsonNode.Parse(raw) as JsonObject ?? []; } catch (JsonException) { } }
        return ((int)r.StatusCode, data, raw);
    }

    static string Qs(params (string, string?)[] kv) => string.Join("&", kv.Where(x => x.Item2 is not null).Select(x => $"{x.Item1}={Uri.EscapeDataString(x.Item2!)}"));
    static StringContent JsonBody(object o) => new(J.Dumps(o), Encoding.UTF8, "application/json");
    static string? S(JsonNode? n) => n is null ? null : n.GetValueKind() == JsonValueKind.String ? n.GetValue<string>() : n.ToJsonString();

    // ---------------------------------------------------------------- Zalo OA
    public async Task<string> ZaloRefresh()
    {
        var cfg = await Settings(true);
        if (string.IsNullOrEmpty(cfg.Get("zalo_refresh_token")) || string.IsNullOrEmpty(cfg.Get("zalo_app_id")) || string.IsNullOrEmpty(cfg.Get("zalo_app_secret")))
            throw new ChannelError("Thiếu App ID / App Secret / Refresh token của Zalo");
        var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["refresh_token"] = cfg.Get("zalo_refresh_token")!, ["app_id"] = cfg.Get("zalo_app_id")!, ["grant_type"] = "refresh_token",
        });
        var (st, data, _) = await Call("zalo", HttpMethod.Post, ZaloOauth, form, new() { ["secret_key"] = cfg.Get("zalo_app_secret")! });
        if (data["access_token"] is null)
            throw new ChannelError($"Làm mới token Zalo thất bại: {S(data["error_description"]) ?? S(data["message"]) ?? st.ToString()}");
        var token = S(data["access_token"])!;
        await SetSetting("zalo_access_token", token);
        if (S(data["refresh_token"]) is { Length: > 0 } rt) await SetSetting("zalo_refresh_token", rt); // refresh token chỉ dùng một lần
        var expiresIn = int.TryParse(S(data["expires_in"]), out var e) ? e : 90000;
        await SetSetting("zalo_token_expires", (DateTimeOffset.UtcNow.ToUnixTimeSeconds() + expiresIn - 600).ToString());
        await db.SaveChangesAsync();
        return token;
    }

    async Task<string> ZaloToken()
    {
        var cfg = await Settings(true);
        long.TryParse(cfg.Get("zalo_token_expires"), out var exp);
        if (!string.IsNullOrEmpty(cfg.Get("zalo_refresh_token")) && exp != 0 && DateTimeOffset.UtcNow.ToUnixTimeSeconds() > exp) return await ZaloRefresh();
        return cfg.Get("zalo_access_token").NullIfEmpty() ?? throw new ChannelError("Chưa cấu hình Access token Zalo OA");
    }

    async Task<JsonObject> ZaloCall(HttpMethod method, string path, Func<HttpContent?>? body = null, bool file = false)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var token = await ZaloToken();
            var (_, data, _) = await Call("zalo", method, ZaloApi + path, body?.Invoke(), new() { ["access_token"] = token }, file ? 30 : 10);
            var err = data["error"] is { } en ? (int)en.GetValue<double>() : 0;
            if (err is -216 or -124 && attempt == 0 && !string.IsNullOrEmpty((await Settings(true)).Get("zalo_refresh_token")))
            {
                await ZaloRefresh(); // token hết hạn → làm mới một lần rồi thử lại
                continue;
            }
            if (err != 0) throw new ChannelError($"Zalo lỗi {err}: {S(data["message"])}");
            return data;
        }
        throw new ChannelError("Zalo: không gọi được API");
    }

    static MultipartFormDataContent FilePart(byte[] data, string name, string mime)
    {
        var m = new MultipartFormDataContent();
        var f = new ByteArrayContent(data);
        f.Headers.ContentType = MediaTypeHeaderValue.Parse(mime);
        m.Add(f, "file", name);
        return m;
    }

    async Task<string?> ZaloSend(string userId, string? text, List<Upload> files)
    {
        string? mid = null;
        var links = new List<string>();
        foreach (var up in files)
        {
            var ext = up.Name.ToLowerInvariant().Split('.')[^1];
            object msg;
            if (up.Kind == "image" && up.Size <= 1024 * 1024 && ext is "jpg" or "jpeg" or "png" or "gif")
            {
                var bytes = await FileStore.Read(up);
                var d = await ZaloCall(HttpMethod.Post, ext == "gif" ? "/v2.0/oa/upload/gif" : "/v2.0/oa/upload/image", () => FilePart(bytes, up.Name, up.Mime), true);
                var el = new { media_type = ext == "gif" ? "gif" : "image", attachment_id = S(d["data"]?["attachment_id"]) };
                msg = new { attachment = new { type = "template", payload = new { template_type = "media", elements = new[] { el } } } };
            }
            else if (ext is "pdf" or "doc" or "docx" && up.Size <= 5 * 1024 * 1024)
            {
                var bytes = await FileStore.Read(up);
                var d = await ZaloCall(HttpMethod.Post, "/v2.0/oa/upload/file", () => FilePart(bytes, up.Name, up.Mime), true);
                msg = new { attachment = new { type = "file", payload = new { token = S(d["data"]?["token"]) } } };
            }
            else
            {   // Zalo OA chỉ nhận jpg/png/gif ≤1MB và pdf/doc/docx ≤5MB: gửi đường dẫn tải về
                links.Add($"{up.Name}: {FileStore.Url(up)}");
                continue;
            }
            var data = await ZaloCall(HttpMethod.Post, "/v3.0/oa/message/cs", () => JsonBody(new { recipient = new { user_id = userId }, message = msg }));
            mid = S(data["data"]?["message_id"]) ?? mid;
        }
        var body = string.Join("\n", new[] { text ?? "" }.Concat(links).Where(x => x != ""));
        if (body != "")
        {
            var data = await ZaloCall(HttpMethod.Post, "/v3.0/oa/message/cs", () => JsonBody(new { recipient = new { user_id = userId }, message = new { text = body } }));
            mid = S(data["data"]?["message_id"]) ?? mid;
        }
        return mid;
    }

    async Task<(string? Name, string? Avatar)> ZaloProfile(string userId)
    {
        var data = await ZaloCall(HttpMethod.Get, "/v3.0/oa/user/detail?" + Qs(("data", J.Dumps(new { user_id = userId }))));
        return (S(data["data"]?["display_name"]), S(data["data"]?["avatar"]));
    }

    async Task<string> ZaloTest()
    {
        var data = await ZaloCall(HttpMethod.Get, "/v2.0/oa/getoa");
        return S(data["data"]?["name"]).NullIfEmpty() ?? "OK";
    }

    // ---------------------------------------------------------------- Messenger
    // token đã dán → token Trang dùng thật (đã kiểm tra loại). Dán nhầm mã người dùng: tự đổi sang mã Trang qua me/accounts.
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> FbResolved = new();

    /// <summary>Mã truy cập của Page hiện tại (xem UsePage / CurPage trong OmniCore.Pages.cs).</summary>
    async Task<string> FbToken()
    {
        var pg = await CurPage();
        if (pg?.Token is { Length: > 0 } t) return t;
        throw new ChannelError("Chưa kết nối Page Facebook nào — vào Cài đặt Fanpage (hoặc Kênh kết nối) để thêm Page");
    }

    /// <summary>Cách cũ (một Page lưu trong cài đặt): dán mã người dùng → tự đổi sang mã Trang. Chỉ dùng để chuyển Page cũ sang danh sách nhiều Page.</summary>
    async Task<string> LegacyFbToken()
    {
        var raw = (await Settings()).Get("fb_page_token").NullIfEmpty() ?? throw new ChannelError("Chưa cấu hình Page access token Messenger");
        if (FbResolved.TryGetValue(raw, out var ok)) return ok;
        var (_, me, _) = await Call("messenger", HttpMethod.Get, $"{FbGraph}/me?" + Qs(("fields", "id,name"), ("metadata", "1"), ("access_token", raw)));
        var typ = S(me["metadata"]?["type"]);
        if (typ is null) return raw; // không xác định được (lỗi mạng / token hỏng) — để lệnh gọi thật báo lỗi
        if (typ == "page")
        {
            FbResolved[raw] = raw;
            if (S(me["id"]) is { Length: > 0 } pid && (await Settings()).Get("fb_page_id") != pid) { await SetSetting("fb_page_id", pid); await db.SaveChangesAsync(); }
            return raw;
        }
        var (_, acc, _) = await Call("messenger", HttpMethod.Get, $"{FbGraph}/me/accounts?" + Qs(("fields", "id,name,access_token"), ("limit", "100"), ("access_token", raw)));
        var pages = Arr(acc["data"]).OfType<JsonObject>().Where(x => !string.IsNullOrEmpty(S(x["access_token"]))).ToList();
        var want = (await Settings()).Get("fb_page_id");
        var page = pages.FirstOrDefault(x => S(x["id"]) == want) ?? (pages.Count == 1 ? pages[0] : null);
        if (page is null)
            throw new ChannelError(pages.Count == 0
                ? $"Mã đã dán là mã NGƯỜI DÙNG ({S(me["name"])}) và tài khoản này không quản lý Trang nào (hoặc thiếu quyền pages_show_list) — hãy dán mã Trang"
                : $"Mã đã dán là mã NGƯỜI DÙNG, tài khoản quản lý {pages.Count} Trang ({string.Join(", ", pages.Select(x => S(x["name"])))}) — hãy dán mã của đúng Trang cần kết nối");
        var ptok = S(page["access_token"])!;
        await SetSetting("fb_page_token", ptok); // lưu luôn mã Trang để các service khác dùng
        await SetSetting("fb_page_id", S(page["id"]));
        await db.SaveChangesAsync();
        FbResolved[raw] = ptok; FbResolved[ptok] = ptok;
        log.LogInformation("messenger: đã tự đổi mã người dùng sang mã Trang {Page}", S(page["name"]));
        return ptok;
    }

    static JsonObject FbCheck(int status, JsonObject data)
    {
        if (status >= 400 || data.ContainsKey("error"))
        {
            var e = data["error"] as JsonObject ?? [];
            var msg = S(e["message"]) ?? status.ToString();
            if (e.Int("code") == 10 || e.Int("error_subcode") == 2018278) msg = "Đã quá 24 giờ kể từ tin nhắn cuối của khách, Messenger không cho phép gửi";
            else if (e.Int("code") == 100 && e.Int("error_subcode") == 33 && msg.Contains("'me'"))
                msg = "Mã truy cập Trang sai loại (đang là mã người dùng) hoặc thiếu quyền — vào Kênh kết nối, dán Page Access Token lấy từ me/accounts rồi bấm Kiểm tra kết nối";
            else if (e.Int("code") == 190) msg = "Page Access Token không hợp lệ hoặc đã hết hạn — hãy tạo token mới";
            throw new ChannelError($"Messenger: {msg}");
        }
        return data;
    }

    async Task<string?> MessengerSend(string psid, string? text, List<Upload> files)
    {
        var msgs = new List<object>();
        if (!string.IsNullOrEmpty(text)) msgs.Add(new { text });
        foreach (var up in files)
            msgs.Add(new { attachment = new { type = up.Kind is "image" or "video" or "audio" ? up.Kind : "file", payload = new { url = FileStore.Url(up), is_reusable = false } } });
        string? mid = null;
        foreach (var m in msgs)
        {
            var (st, data, _) = await Call("messenger", HttpMethod.Post, $"{FbGraph}/me/messages?" + Qs(("access_token", await FbToken())),
                JsonBody(new { recipient = new { id = psid }, messaging_type = "RESPONSE", message = m }), timeoutSec: 30);
            mid = S(FbCheck(st, data)["message_id"]) ?? mid;
        }
        return mid;
    }

    async Task<(string? Name, string? Avatar)> MessengerProfile(string psid)
    {
        var tok = await FbToken();
        var (st, data, _) = await Call("messenger", HttpMethod.Get, $"{FbGraph}/{psid}?" + Qs(("fields", "name,first_name,last_name,profile_pic"), ("access_token", tok)));
        if (data["error"] is JsonObject e)
        {
            // Ứng dụng chưa được duyệt quyền tra hồ sơ (lỗi #3 / #10 / #230): lấy tên qua danh sách người tham gia hội thoại của Trang.
            try
            {
                var (_, cv, _) = await Call("messenger", HttpMethod.Get, $"{FbGraph}/me/conversations?" + Qs(("platform", "messenger"), ("user_id", psid),
                    ("fields", "participants"), ("access_token", tok)));
                var who = Arr(cv["data"]).OfType<JsonObject>().SelectMany(x => Arr(x["participants"]?["data"]).OfType<JsonObject>())
                    .FirstOrDefault(x => S(x["id"]) == psid);
                if (S(who?["name"]) is { Length: > 0 } nm)
                {
                    string? pic = null;
                    var (_, pi, _) = await Call("messenger", HttpMethod.Get, $"{FbGraph}/{psid}/picture?" + Qs(("redirect", "0"), ("type", "large"), ("access_token", tok)));
                    if (pi["data"]?["is_silhouette"]?.GetValueKind() != JsonValueKind.True) pic = S(pi["data"]?["url"]);
                    return (nm, pic);
                }
            }
            catch (Exception) { /* báo lỗi gốc bên dưới */ }
            var code = e.Int("code");
            var hint = code is 3 or 10 or 230 ? " — ứng dụng Meta chưa được duyệt quyền xem hồ sơ khách (Business Asset User Profile Access); tên sẽ tự hiện khi được duyệt" : "";
            throw new ChannelError($"Messenger hồ sơ {psid}: ({S(e["code"])}) {S(e["message"])}{hint}");
        }
        var d = FbCheck(st, data);
        var name = string.Join(" ", new[] { S(d["last_name"]), S(d["first_name"]) }.Where(x => !string.IsNullOrEmpty(x))).NullIfEmpty() ?? S(d["name"]);
        return (name.NullIfEmpty(), S(d["profile_pic"]));
    }

    static readonly string[] FbNeed = ["pages_messaging", "pages_manage_metadata", "pages_read_engagement", "pages_read_user_content", "pages_manage_engagement"];

    async Task<string> MessengerTest()
    {
        var tok = await FbToken(); // tự đổi mã người dùng → mã Trang nếu cần
        var (st, data, _) = await Call("messenger", HttpMethod.Get, $"{FbGraph}/me?" + Qs(("fields", "id,name"), ("metadata", "1"), ("access_token", tok)));
        var err = data["error"] as JsonObject ?? [];
        if (err.Int("code") == 190) throw new ChannelError("Page Access Token không hợp lệ hoặc đã hết hạn — hãy tạo token mới");
        if (S(data["metadata"]?["type"]) is { } typ && typ != "page")
            throw new ChannelError("Mã truy cập không phải mã Trang — hãy dán mã Trang (lấy từ me/accounts)");
        var name = S(data["name"]).NullIfEmpty() ?? "Trang";
        if (err.Count > 0 && data["name"] is null) name = "(không đọc được tên Trang)";
        // token tự kiểm tra chính nó: quyền đã cấp + hạn dùng
        var notes = new List<string>();
        try
        {
            var (_, dbg, _) = await Call("messenger", HttpMethod.Get, $"{FbGraph}/debug_token?" + Qs(("input_token", tok), ("access_token", tok)));
            var d = dbg["data"] as JsonObject ?? [];
            var scopes = Arr(d["scopes"]).Select(x => S(x) ?? "").ToHashSet();
            if (scopes.Count > 0)
            {
                if (!scopes.Contains("pages_messaging")) throw new ChannelError($"Mã Trang {name} thiếu quyền pages_messaging — không gửi được tin nhắn. Tạo lại mã có quyền này");
                var miss = FbNeed.Where(x => !scopes.Contains(x)).ToList();
                if (miss.Count > 0) notes.Add("thiếu quyền " + string.Join(", ", miss) + " (bình luận / webhook có thể không chạy)");
            }
            var exp = d["expires_at"] is { } e && e.GetValueKind() == JsonValueKind.Number ? e.GetValue<long>() : 0;
            if (exp > 0) notes.Add($"mã sẽ HẾT HẠN lúc {Clock.FromUnixMs(exp * 1000).AddHours(7):HH:mm dd/MM} — nên dùng mã Trang lấy từ mã người dùng đã gia hạn để không hết hạn");
        }
        catch (ChannelError) { throw; }
        catch (Exception) { /* debug_token chỉ để tham khảo */ }
        return notes.Count == 0 ? $"{name} — đủ quyền, mã không hết hạn" : $"{name} — lưu ý: {string.Join("; ", notes)}";
    }

    // ---------------------------------------------------------------- WhatsApp Cloud API
    async Task<(string Pid, string Tok)> Wa()
    {
        var cfg = await Settings();
        if (string.IsNullOrEmpty(cfg.Get("wa_phone_id")) || string.IsNullOrEmpty(cfg.Get("wa_token")))
            throw new ChannelError("Chưa cấu hình WhatsApp (Phone number ID / Access token)");
        return (cfg.Get("wa_phone_id")!, cfg.Get("wa_token")!);
    }

    static JsonObject WaCheck(int status, JsonObject data)
    {
        if (status >= 400 || data.ContainsKey("error"))
        {
            var e = data["error"] as JsonObject ?? [];
            var msg = S(e["message"]) ?? status.ToString();
            if (e.Int("code") == 131047) msg = "Đã quá 24 giờ kể từ tin nhắn cuối của khách, WhatsApp chỉ cho gửi tin mẫu (template)";
            throw new ChannelError($"WhatsApp: {msg}");
        }
        return data;
    }

    async Task<string?> WhatsappSend(string waId, string? text, List<Upload> files)
    {
        var (pid, tok) = await Wa();
        var bodies = new List<Dictionary<string, object?>>();
        var caption = text;
        foreach (var up in files)
        {
            var typ = up.Kind is "image" or "video" or "audio" ? up.Kind : "document";
            var media = new Dictionary<string, object?> { ["link"] = FileStore.Url(up) };
            if (typ == "document") media["filename"] = up.Name;
            if (!string.IsNullOrEmpty(caption) && typ != "audio") { media["caption"] = caption.Trunc(1024); caption = null; } // chữ đi kèm tệp đầu tiên
            bodies.Add(new() { ["type"] = typ, [typ] = media });
        }
        if (!string.IsNullOrEmpty(caption)) bodies.Insert(0, new() { ["type"] = "text", ["text"] = new { preview_url = false, body = caption } });
        string? mid = null;
        foreach (var b in bodies)
        {
            var payload = new Dictionary<string, object?> { ["messaging_product"] = "whatsapp", ["recipient_type"] = "individual", ["to"] = waId };
            foreach (var (k, v) in b) payload[k] = v;
            var (st, data, _) = await Call("whatsapp", HttpMethod.Post, $"{FbGraph}/{pid}/messages", JsonBody(payload), new() { ["Authorization"] = $"Bearer {tok}" }, 30);
            mid = S((WaCheck(st, data)["messages"] as JsonArray)?.FirstOrDefault()?["id"]) ?? mid;
        }
        return mid;
    }

    async Task<string> WhatsappTest()
    {
        var (pid, tok) = await Wa();
        var (st, data, _) = await Call("whatsapp", HttpMethod.Get, $"{FbGraph}/{pid}?" + Qs(("fields", "display_phone_number,verified_name")), null, new() { ["Authorization"] = $"Bearer {tok}" });
        var d = WaCheck(st, data);
        return $"{S(d["verified_name"])} {S(d["display_phone_number"])}".Trim().NullIfEmpty() ?? "OK";
    }

    // ---------------------------------------------------------------- Email (SMTP + IMAP, MailKit)
    async Task<Dictionary<string, string?>> EmailCfg()
    {
        var cfg = await Settings(true);
        if (string.IsNullOrEmpty(cfg.Get("smtp_host")) || string.IsNullOrEmpty(cfg.Get("email_address")))
            throw new ChannelError("Chưa cấu hình máy chủ gửi email (SMTP)");
        return cfg;
    }

    static SecureSocketOptions SmtpSec(string sec) => sec switch
    {
        "ssl" => SecureSocketOptions.SslOnConnect, "starttls" => SecureSocketOptions.StartTls, _ => SecureSocketOptions.None,
    };

    async Task<SmtpClient> SmtpConnect(Dictionary<string, string?> cfg, int timeoutMs)
    {
        var port = int.TryParse(cfg.Get("smtp_port"), out var p) ? p : 587;
        var sec = cfg.Get("smtp_security").NullIfEmpty() ?? (port == 465 ? "ssl" : "starttls");
        var smtp = new SmtpClient { Timeout = timeoutMs };
        await smtp.ConnectAsync(cfg.Get("smtp_host"), port, SmtpSec(sec));
        if (!string.IsNullOrEmpty(cfg.Get("smtp_user"))) await smtp.AuthenticateAsync(cfg.Get("smtp_user"), cfg.Get("smtp_pass") ?? "");
        return smtp;
    }

    public async Task<string> SmtpSend(string to, string subject, string text, string? inReplyTo = null, List<Upload>? files = null)
    {
        var cfg = await EmailCfg();
        var msg = new MimeMessage();
        msg.From.Add(new MailboxAddress(cfg.Get("email_from_name") ?? "", cfg.Get("email_address")));
        msg.To.Add(MailboxAddress.Parse(to));
        msg.Subject = subject;
        msg.Date = DateTimeOffset.Now;
        var domain = cfg.Get("email_address")!.Split('@')[^1];
        msg.MessageId = MimeKit.Utils.MimeUtils.GenerateMessageId(domain);
        if (!string.IsNullOrEmpty(inReplyTo)) { msg.InReplyTo = inReplyTo.Trim('<', '>'); msg.References.Add(inReplyTo.Trim('<', '>')); }
        var body = text + (!string.IsNullOrEmpty(cfg.Get("email_signature")) ? "\n\n--\n" + cfg.Get("email_signature") : "");
        var bb = new BodyBuilder { TextBody = body };
        foreach (var up in files ?? []) bb.Attachments.Add(up.Name, await FileStore.Read(up), ContentType.Parse(up.Mime.NullIfEmpty() ?? "application/octet-stream"));
        msg.Body = bb.ToMessageBody();
        var port = int.TryParse(cfg.Get("smtp_port"), out var p) ? p : 587;
        var sw = Stopwatch.StartNew();
        try
        {
            using var smtp = await SmtpConnect(cfg, 20000);
            await smtp.SendAsync(msg);
            await smtp.DisconnectAsync(true);
        }
        catch (Exception e) when (e is not ChannelError)
        {
            OpsLog.Conn("api.call", LogLevel.Error, new { channel = "email", proto = "smtp", host = cfg.Get("smtp_host"), port, status = "error", ms = sw.ElapsedMilliseconds, error = e.Message.Trunc(300) });
            throw new ChannelError($"Email: gửi thất bại — {e.Message}");
        }
        OpsLog.Conn("api.call", LogLevel.Information, new { channel = "email", proto = "smtp", host = cfg.Get("smtp_host"), port, status = "ok", ms = sw.ElapsedMilliseconds, files = files is { Count: > 0 } ? files.Count : (int?)null });
        return $"<{msg.MessageId}>";
    }

    async Task<string> EmailSend(Conversation conv, string? text, List<Upload> files)
    {
        var lastIn = await db.Messages.Where(m => m.ConversationId == conv.Id && m.Direction == "in" && m.ExternalId != null)
            .OrderByDescending(m => m.Id).Select(m => m.ExternalId).FirstOrDefaultAsync();
        var subj = conv.Subject.NullIfEmpty() ?? "Phản hồi từ chúng tôi";
        if (!subj.StartsWith("re:", StringComparison.OrdinalIgnoreCase)) subj = "Re: " + subj;
        return await SmtpSend(conv.ExternalUserId, subj, text.NullIfEmpty() ?? "(Tệp đính kèm)", lastIn, files);
    }

    async Task<ImapClient> Imap()
    {
        var cfg = await Settings(true);
        if (string.IsNullOrEmpty(cfg.Get("imap_host"))) throw new ChannelError("Chưa cấu hình máy chủ nhận email (IMAP)");
        var port = int.TryParse(cfg.Get("imap_port"), out var p) ? p : 993;
        var c = new ImapClient { Timeout = 20000 };
        await c.ConnectAsync(cfg.Get("imap_host"), port, port == 993 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTlsWhenAvailable);
        await c.AuthenticateAsync(cfg.Get("imap_user").NullIfEmpty() ?? cfg.Get("email_address"), cfg.Get("imap_pass") ?? "");
        return c;
    }

    static readonly Regex Quoted = new(@"^\s*(On .+wrote:|Vào .+đã viết:|-----\s*Original Message|From: .+@)");

    /// <summary>Bỏ phần trích dẫn thư trước trong thư trả lời.</summary>
    public static string StripQuoted(string text)
    {
        var outp = new List<string>();
        foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
        {
            if (Quoted.IsMatch(line)) break;
            if (line.StartsWith('>')) continue;
            outp.Add(line);
        }
        return string.Join("\n", outp).Trim().Trunc(20000);
    }

    static string HtmlToText(string html)
    {
        var t = Regex.Replace(html, @"<(script|style)[^>]*>.*?</\1>", "", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"<br\s*/?>|</p>|</div>", "\n", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, "<[^>]+>", "");
        return t.Replace("&nbsp;", " ");
    }

    /// <summary>Lấy thư chưa đọc trong INBOX (đánh dấu đã đọc).</summary>
    public async Task<int> EmailFetch(int limit = 50)
    {
        var cfg = await Settings(true);
        if (cfg.Get("email_enabled") != "1" || string.IsNullOrEmpty(cfg.Get("imap_host"))) return 0;
        var own = (cfg.Get("email_address") ?? "").ToLowerInvariant();
        var n = 0;
        using var imap = await Imap();
        try
        {
            var inbox = imap.Inbox;
            await inbox.OpenAsync(MailKit.FolderAccess.ReadWrite);
            foreach (var uid in (await inbox.SearchAsync(SearchQuery.NotSeen)).Take(limit))
            {
                var msg = await inbox.GetMessageAsync(uid);
                await inbox.StoreAsync(uid, new MailKit.StoreFlagsRequest(MailKit.StoreAction.Add, MailKit.MessageFlags.Seen) { Silent = true });
                var from = msg.From.Mailboxes.FirstOrDefault();
                var addr = (from?.Address ?? "").ToLowerInvariant();
                if (addr == "" || addr == own) continue;
                var text = msg.TextBody ?? (msg.HtmlBody is { } h ? HtmlToText(h) : "");
                var atts = new JsonArray();
                var raw = new List<(byte[] Data, string? Name, string? Mime)>();
                foreach (var part in msg.Attachments.OfType<MimePart>())
                {
                    using var ms = new MemoryStream();
                    await part.Content.DecodeToAsync(ms);
                    raw.Add((ms.ToArray(), part.FileName, part.ContentType.MimeType));
                }
                long? when = msg.Date != DateTimeOffset.MinValue ? msg.Date.ToUnixTimeMilliseconds() : null;
                var mid = msg.MessageId is { Length: > 0 } x ? $"<{x}>" : null;
                if (await Ingest("email", addr, StripQuoted(text), raw.Select(r => new InAtt("file", null, r.Name, r.Mime, Data: r.Data)).ToList(),
                        mid, when, name: from?.Name.NullIfEmpty() ?? addr, contact: addr, subject: (msg.Subject ?? "").Trunc(300)) is not null)
                    n++;
            }
        }
        finally
        {
            try { await imap.DisconnectAsync(true); } catch { }
        }
        return n;
    }

    async Task<string> EmailTest()
    {
        var cfg = await EmailCfg();
        try
        {
            using var smtp = await SmtpConnect(cfg, 15000);
            await smtp.DisconnectAsync(true);
        }
        catch (Exception e) when (e is not ChannelError) { throw new ChannelError($"SMTP: {e.Message}"); }
        var res = "SMTP OK";
        if (!string.IsNullOrEmpty(cfg.Get("imap_host")))
        {
            try
            {
                using var imap = await Imap();
                await imap.DisconnectAsync(true);
                res += ", IMAP OK";
            }
            catch (Exception e) { throw new ChannelError($"SMTP OK nhưng IMAP lỗi: {e.Message}"); }
        }
        return $"{cfg.Get("email_address")} ({res})";
    }

    // ---------------------------------------------------------------- SMS
    /// <summary>84912345678 / +84 912 345 678 → 0912345678; số khác giữ nguyên chữ số.</summary>
    public static string? PhoneLocal(string? p)
    {
        if (string.IsNullOrEmpty(p)) return null;
        var d = Regex.Replace(p, @"\D", "");
        if (d.StartsWith("84") && d.Length is 11 or 12) return "0" + d[2..];
        return d.NullIfEmpty();
    }

    public static string PhoneE164(string p)
    {
        var d = Regex.Replace(p, @"\D", "");
        if (d.StartsWith('0')) d = "84" + d[1..];
        return "+" + d;
    }

    static AuthenticationHeaderValue Basic(string u, string p) => new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{u}:{p}")));

    async Task<string?> SmsSend(string phone, string? text, List<Upload> files)
    {
        if (files.Count > 0) // SMS không mang tệp: gửi đường dẫn
            text = string.Join("\n", new[] { text ?? "" }.Concat(files.Select(up => $"{up.Name}: {FileStore.Url(up)}")).Where(x => x != ""));
        var cfg = await Settings(true);
        var prov = cfg.Get("sms_provider");
        if (prov == "twilio")
        {
            var (sid, tok) = (cfg.Get("sms_twilio_sid"), cfg.Get("sms_twilio_token"));
            if (string.IsNullOrEmpty(sid) || string.IsNullOrEmpty(tok) || string.IsNullOrEmpty(cfg.Get("sms_from")))
                throw new ChannelError("Chưa cấu hình Twilio (Account SID / Auth token / Số gửi)");
            var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["To"] = PhoneE164(phone), ["From"] = cfg.Get("sms_from")!, ["Body"] = text ?? "" });
            var (st, d, _) = await Call("sms", HttpMethod.Post, $"{TwilioApi}/Accounts/{sid}/Messages.json", form, new() { ["Authorization"] = Basic(sid, tok).ToString() });
            if (st >= 400) throw new ChannelError($"SMS Twilio: {S(d["message"]) ?? st.ToString()}");
            return S(d["sid"]);
        }
        if (prov == "http")
        {
            if (string.IsNullOrEmpty(cfg.Get("sms_http_url"))) throw new ChannelError("Chưa cấu hình địa chỉ API của nhà cung cấp SMS");
            var h = !string.IsNullOrEmpty(cfg.Get("sms_http_token")) ? new Dictionary<string, string> { ["Authorization"] = $"Bearer {cfg.Get("sms_http_token")}" } : null;
            var (st, d, raw) = await Call("sms", HttpMethod.Post, cfg.Get("sms_http_url")!, JsonBody(new { to = phone, text, from = cfg.Get("sms_from") }), h);
            if (st >= 400) throw new ChannelError($"SMS: nhà cung cấp trả lỗi HTTP {st}: {raw.Trunc(200)}");
            return S(d["id"]).NullIfEmpty();
        }
        throw new ChannelError("Chưa chọn nhà cung cấp SMS");
    }

    async Task<string> SmsTest()
    {
        var cfg = await Settings(true);
        if (cfg.Get("sms_provider") == "twilio")
        {
            var (sid, tok) = (cfg.Get("sms_twilio_sid"), cfg.Get("sms_twilio_token"));
            if (string.IsNullOrEmpty(sid) || string.IsNullOrEmpty(tok)) throw new ChannelError("Thiếu Account SID / Auth token");
            var (st, d, _) = await Call("sms", HttpMethod.Get, $"{TwilioApi}/Accounts/{sid}.json", null, new() { ["Authorization"] = Basic(sid, tok).ToString() });
            if (st >= 400) throw new ChannelError($"Twilio: {S(d["message"]) ?? st.ToString()}");
            return S(d["friendly_name"]).NullIfEmpty() ?? "Twilio OK";
        }
        if (cfg.Get("sms_provider") == "http")
        {
            if (string.IsNullOrEmpty(cfg.Get("sms_http_url"))) throw new ChannelError("Thiếu địa chỉ API gửi SMS");
            return "Đã lưu cấu hình (gửi thử một tin để kiểm tra)";
        }
        throw new ChannelError("Chưa chọn nhà cung cấp SMS");
    }

    // ---------------------------------------------------------------- điều phối gửi / kiểm tra
    /// <summary>Gửi chữ và/hoặc tệp cho khách trên kênh của hội thoại.</summary>
    public async Task<string?> Send(Conversation conv, string? text, List<Upload>? files = null)
    {
        files ??= [];
        if (conv.Channel == "messenger") await UsePage(conv.PageId); // gửi bằng mã của đúng Page đang trò chuyện với khách
        return conv.Channel switch
        {
            "email" => await EmailSend(conv, text, files),
            "zalo" => await ZaloSend(conv.ExternalUserId, text, files),
            "messenger" => await MessengerSend(conv.ExternalUserId, text, files),
            "whatsapp" => await WhatsappSend(conv.ExternalUserId, text, files),
            "sms" => await SmsSend(conv.ExternalUserId, text, files),
            "call" => await CallSms(conv, text, files),
            "web" or "app" => null, // khách tự kéo tin về qua khung chat
            _ => throw new ChannelError($"Kênh không hỗ trợ: {conv.Channel}"),
        };
    }

    /// <summary>Hội thoại kênh gọi điện: tin nhắn chữ gửi cho khách qua SMS (nếu đã cấu hình nhà cung cấp SMS).</summary>
    async Task<string?> CallSms(Conversation conv, string? text, List<Upload> files)
    {
        if (string.IsNullOrEmpty((await Settings(true)).Get("sms_provider")))
            throw new ChannelError("Hội thoại cuộc gọi: chưa cấu hình SMS nên không nhắn tin được — hãy bấm Gọi lại cho khách");
        return await SmsSend(conv.ExternalUserId, text, files);
    }

    public static readonly string[] Testers = ["ai", "zalo", "messenger", "whatsapp", "email", "sms"];

    public async Task<string> TestChannel(string ch) => ch switch
    {
        "ai" => await ai.Test(),
        "zalo" => await ZaloTest(),
        "messenger" => await MessengerTest(),
        "whatsapp" => await WhatsappTest(),
        "email" => await EmailTest(),
        "sms" => await SmsTest(),
        _ => throw new ApiError(404),
    };
}
