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
    ["omnichannel"] = (Url("OMNICHANNEL_URL", "http://omnichannel:8080"), ["/api/conversations", "/api/tickets", "/api/channels", "/api/fb",
        "/api/me", "/api/monitor", "/api/routing", "/api/quick-replies", "/api/internal", "/api/history", "/api/email", "/api/ai/reply"]),
    ["channels"] = (Url("CHANNELS_URL", "http://channels:8080"), ["/api/webhooks", "/api/livechat", "/api/survey"]),
    ["files"] = (Url("FILES_URL", "http://files:8080"), ["/api/uploads", "/files"]),
    ["reporting"] = (Url("REPORTING_URL", "http://reporting:8080"), ["/api/reports", "/api/home"]),
    ["realtime"] = (Url("REALTIME_URL", "http://realtime:8080"), ["/api/stream"]),
    ["telephony"] = (Url("TELEPHONY_URL", "http://telephony:8080"), ["/api/calls"]),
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
    foreach (var f in new[] { "app.js", "omni.js", "home.js", "calls.js", "style.css", "index.html" })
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
    foreach (var a in new[] { "/style.css", "/omni.js", "/home.js", "/calls.js", "/app.js" }) html = html.Replace($"\"{a}\"", $"\"{a}?v={version}\"");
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
