// api-gateway: cổng vào duy nhất. Phục vụ giao diện web (wwwroot = thư mục static/ của bản gốc, giữ nguyên)
// và chuyển tiếp /api/* tới đúng microservice (YARP). Không truy cập CSDL.
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.StaticFiles;
using Yarp.ReverseProxy.Configuration;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(o => { o.SingleLine = true; o.TimestampFormat = "yyyy-MM-ddTHH:mm:ss "; });
builder.Logging.AddFilter("Yarp", LogLevel.Warning);
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
var maxMb = int.TryParse(Environment.GetEnvironmentVariable("UPLOAD_MAX_MB"), out var m) && m > 0 ? m : 25;
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = (maxMb + 2) * 1024L * 1024);
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

// ------------------------------------------------------------------ bảng định tuyến: tiền tố đường dẫn → service
static string Url(string env, string dflt) => (Environment.GetEnvironmentVariable(env) ?? dflt).TrimEnd('/') + "/";
var services = new Dictionary<string, (string Url, string[] Prefixes)>
{
    ["identity"] = (Url("IDENTITY_URL", "http://identity:8080"), ["/api/auth", "/api/users", "/api/teams"]),
    ["crm"] = (Url("CRM_URL", "http://crm:8080"), ["/api/customers", "/api/leads", "/api/deals", "/api/tasks", "/api/activities",
        "/api/dashboard", "/api/export", "/api/import", "/api/public", "/api/ai/score-lead", "/api/ai/email", "/api/ai/summary", "/api/ai/ask"]),
    ["omnichannel"] = (Url("OMNICHANNEL_URL", "http://omnichannel:8080"), ["/api/conversations", "/api/tickets", "/api/channels", "/api/fb", "/api/fanpage",
        "/api/me", "/api/monitor", "/api/routing", "/api/quick-replies", "/api/internal", "/api/history", "/api/email", "/api/ai/reply"]),
    ["channels"] = (Url("CHANNELS_URL", "http://channels:8080"), ["/api/webhooks", "/api/livechat", "/api/survey"]),
    ["files"] = (Url("FILES_URL", "http://files:8080"), ["/api/uploads", "/files"]),
    ["reporting"] = (Url("REPORTING_URL", "http://reporting:8080"), ["/api/reports", "/api/home"]),
    ["realtime"] = (Url("REALTIME_URL", "http://realtime:8080"), ["/api/stream"]),
    ["telephony"] = (Url("TELEPHONY_URL", "http://telephony:8080"), ["/api/calls", "/api/telesale"]),
};
var routes = new List<RouteConfig>();
var clusters = new List<ClusterConfig>();
foreach (var (name, (url, prefixes)) in services)
{
    clusters.Add(new ClusterConfig
    {
        ClusterId = name,
        Destinations = new Dictionary<string, DestinationConfig> { ["d1"] = new() { Address = url } },
        HttpRequest = new Yarp.ReverseProxy.Forwarder.ForwarderRequestConfig
        {
            ActivityTimeout = name == "realtime" ? TimeSpan.FromHours(12) : TimeSpan.FromMinutes(10), // SSE / AI có thể chạy lâu
        },
    });
    for (var i = 0; i < prefixes.Length; i++)
    {
        routes.Add(new RouteConfig { RouteId = $"{name}-{i}-exact", ClusterId = name, Match = new RouteMatch { Path = prefixes[i] } });
        routes.Add(new RouteConfig { RouteId = $"{name}-{i}", ClusterId = name, Match = new RouteMatch { Path = prefixes[i] + "/{**rest}" } });
    }
}
builder.Services.AddReverseProxy().LoadFromMemory(routes, clusters);

var app = builder.Build();
app.UseForwardedHeaders();

// ------------------------------------------------------------------ giao diện web
var webRoot = Environment.GetEnvironmentVariable("WEB_ROOT")
              ?? (Directory.Exists(Path.Combine(AppContext.BaseDirectory, "wwwroot")) ? Path.Combine(AppContext.BaseDirectory, "wwwroot")
                  : Path.Combine(app.Environment.ContentRootPath, "wwwroot"));
string Read(string f) => File.ReadAllText(Path.Combine(webRoot, f), Encoding.UTF8);

// Phiên bản tài nguyên thay đổi khi nội dung JS/CSS thay đổi → trình duyệt không bao giờ chạy JS/CSS cũ sau khi cập nhật.
string AssetVersion()
{
    using var sha = SHA256.Create();
    foreach (var f in new[] { "app.js", "omni.js", "home.js", "calls.js", "telesale.js", "fanpage.js", "style.css", "index.html" })
    {
        var p = Path.Combine(webRoot, f);
        if (!File.Exists(p)) continue;
        var b = File.ReadAllBytes(p);
        sha.TransformBlock(b, 0, b.Length, null, 0);
    }
    sha.TransformFinalBlock([], 0, 0);
    return Convert.ToHexString(sha.Hash!)[..10].ToLowerInvariant();
}
var version = AssetVersion();
string IndexHtml()
{
    var html = Read("index.html");
    foreach (var a in new[] { "/style.css", "/omni.js", "/home.js", "/calls.js", "/telesale.js", "/fanpage.js", "/app.js" }) html = html.Replace($"\"{a}\"", $"\"{a}?v={version}\"");
    return html;
}
var index = IndexHtml();

IResult Page(HttpContext ctx, string html, string cache)
{
    ctx.Response.Headers.CacheControl = cache;
    return Results.Content(html, "text/html; charset=utf-8");
}

app.MapGet("/", (HttpContext ctx) => Page(ctx, index, "no-cache, no-store, must-revalidate"));
app.MapGet("/index.html", (HttpContext ctx) => Page(ctx, index, "no-cache, no-store, must-revalidate"));
app.MapGet("/survey/{token}", (HttpContext ctx, string token) => Page(ctx, Read("survey.html"), "no-cache"));
// Trang công khai cho Meta/Zalo (URL chính sách quyền riêng tư, hướng dẫn xóa dữ liệu). Thông tin lấy từ .env: ORG_NAME, ORG_EMAIL, ORG_PHONE, ORG_ADDRESS.
string Legal(HttpContext ctx, string tpl)
{
    static string E(string? s) => System.Net.WebUtility.HtmlEncode(s ?? "");
    string Env(string k) => (Environment.GetEnvironmentVariable(k) ?? "").Trim();
    var host = Env("PUBLIC_URL") is { Length: > 0 } pu && Uri.TryCreate(pu, UriKind.Absolute, out var u) ? u.Host : ctx.Request.Host.Host;
    var org = Env("ORG_NAME") is { Length: > 0 } o ? o : host;
    var rows = new List<string>();
    if (Env("ORG_EMAIL") is { Length: > 0 } em) rows.Add($"<li>Email: <a href=\"mailto:{E(em)}\">{E(em)}</a></li>");
    if (Env("ORG_PHONE") is { Length: > 0 } ph) rows.Add($"<li>Điện thoại / Phone: {E(ph)}</li>");
    if (Env("ORG_ADDRESS") is { Length: > 0 } ad) rows.Add($"<li>Địa chỉ / Address: {E(ad)}</li>");
    rows.Add("<li>Tin nhắn tới Fanpage của chúng tôi / Message our Facebook Page</li>");
    var updated = File.GetLastWriteTimeUtc(Path.Combine(webRoot, "legal", tpl)).ToString("dd/MM/yyyy");
    const string css = "*{box-sizing:border-box}body{margin:0;font-family:-apple-system,BlinkMacSystemFont,\"Segoe UI\",Roboto,Arial,sans-serif;background:#f4f5fb;color:#1f2937;line-height:1.65}"
        + "main{max-width:820px;margin:32px auto;background:#fff;border-radius:16px;box-shadow:0 10px 40px rgba(17,24,39,.08);padding:36px 40px}"
        + "h1{font-size:26px;margin:0 0 4px}h2{font-size:18px;margin:26px 0 8px}.meta{color:#6b7280;font-size:13px;margin:0 0 22px}a{color:#4f46e5}"
        + "hr{border:0;border-top:1px solid #e5e7eb;margin:34px 0 8px}ul,ol{padding-left:22px}@media(max-width:600px){main{margin:0;border-radius:0;padding:24px 18px}}";
    return Read(Path.Combine("legal", tpl)).Replace("{{CSS}}", css).Replace("{{ORG}}", E(org)).Replace("{{HOST}}", E(host))
        .Replace("{{UPDATED}}", updated).Replace("{{CONTACT}}", $"<ul>{string.Join("", rows)}</ul>");
}
foreach (var p in new[] { "/privacy", "/privacy-policy", "/chinh-sach-bao-mat" })
    app.MapGet(p, (HttpContext ctx) => Page(ctx, Legal(ctx, "privacy.tpl"), "public, max-age=3600"));
foreach (var p in new[] { "/data-deletion", "/xoa-du-lieu" })
    app.MapGet(p, (HttpContext ctx) => Page(ctx, Legal(ctx, "data-deletion.tpl"), "public, max-age=3600"));
app.MapGet("/terms", (HttpContext ctx) => Results.Redirect("/privacy"));
app.MapGet("/api/health", () => Results.Json(new { ok = true }));
app.MapGet("/healthz", () => Results.Json(new { ok = true, service = "gateway" }));

var types = new FileExtensionContentTypeProvider();
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(webRoot),
    ContentTypeProvider = types,
    OnPrepareResponse = c =>
    {
        var p = c.Context.Request.Path.Value ?? "";
        if (p.EndsWith(".js") || p.EndsWith(".css") || p.EndsWith(".html"))
            c.Context.Response.Headers.CacheControl = "no-cache"; // luôn hỏi lại (ETag → 304 khi không đổi)
    },
});

app.MapReverseProxy();
app.Logger.LogInformation("gateway.start web_root={Root} asset_version={V}", webRoot, version);
app.Run();
