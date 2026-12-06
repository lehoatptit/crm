using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Omini.Shared.Data;
using Omini.Shared.Logging;
using StackExchange.Redis;

namespace Omini.Shared.Web;

/// <summary>Cấu hình chung cho mọi microservice: CSDL, JSON, log, lỗi, Redis, HTTP client ra ngoài.</summary>
public static class ServiceDefaults
{
    public static string ConnectionString()
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__Default") ?? Environment.GetEnvironmentVariable("DATABASE_URL");
        if (string.IsNullOrWhiteSpace(cs)) cs = "Host=localhost;Port=5432;Database=omini;Username=omini;Password=omini";
        if (cs.StartsWith("postgres://") || cs.StartsWith("postgresql://"))
        {
            var u = new Uri(cs);
            var ui = u.UserInfo.Split(':', 2);
            cs = new NpgsqlConnectionStringBuilder
            {
                Host = u.Host, Port = u.Port > 0 ? u.Port : 5432, Database = u.AbsolutePath.Trim('/'),
                Username = Uri.UnescapeDataString(ui[0]), Password = ui.Length > 1 ? Uri.UnescapeDataString(ui[1]) : null,
            }.ConnectionString;
        }
        return cs;
    }

    public static void AddDb(this IServiceCollection s, int pool = 64) =>
        s.AddDbContextPool<AppDb>(o => o.UseNpgsql(ConnectionString(), n => n.CommandTimeout(60))
            .UseQueryTrackingBehavior(QueryTrackingBehavior.TrackAll), pool);

    public static WebApplicationBuilder AddOmini(this WebApplicationBuilder b, string service)
    {
        OpsLog.ServiceName = service;
        if (Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER") == "true" && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SECRET_KEY")))
            throw new InvalidOperationException("Thiếu SECRET_KEY (đặt trong .env, giống nhau cho mọi service)");
        b.Logging.ClearProviders();
        b.Logging.AddSimpleConsole(o => { o.SingleLine = true; o.TimestampFormat = "yyyy-MM-ddTHH:mm:ss "; });
        b.Logging.AddProvider(new OpsLoggerProvider());
        b.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Warning);
        b.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);

        b.Services.Configure<JsonOptions>(o => J.Configure(o.SerializerOptions));
        b.Services.AddDb();
        b.Services.AddSingleton<Poke>();
        b.Services.AddHttpClient("ext", c => c.Timeout = TimeSpan.FromSeconds(30))
            .AddHttpMessageHandler(() => new LoggedHandler());
        b.Services.AddHttpClient("ai", c => c.Timeout = TimeSpan.FromMinutes(10))
            .AddHttpMessageHandler(() => new LoggedHandler("ai"));
        b.Services.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
            o.KnownIPNetworks.Clear();
            o.KnownProxies.Clear();
        });
        b.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = (Files.FileStore.MaxMb + 2) * 1024L * 1024);
        return b;
    }

    public static WebApplication UseOmini(this WebApplication app)
    {
        app.UseForwardedHeaders();
        app.Use(ErrorAndAccessLog);
        app.MapGet("/healthz", () => Results.Json(new { ok = true, service = OpsLog.ServiceName }));
        app.Logger.LogInformation("service.start log_dir={Dir} pid={Pid}", OpsLog.Dir, Environment.ProcessId);
        return app;
    }

    static readonly string[] Polls = ["/api/conversations/unread", "/api/livechat/messages", "/api/internal/unread", "/api/me/presence"];

    /// <summary>Lỗi → {"detail"}; ghi service/access.log (ghi dữ liệu, lỗi, chậm) và connection/webhook.log.</summary>
    static async Task ErrorAndAccessLog(HttpContext ctx, Func<Task> next)
    {
        var p = ctx.Request.Path.Value ?? "";
        var sw = Stopwatch.StartNew();
        string? err = null;
        try
        {
            await next();
        }
        catch (ApiError e)
        {
            await WriteError(ctx, e.Status, e.Detail);
        }
        catch (BadHttpRequestException e)
        {
            await WriteError(ctx, e.StatusCode == 413 ? 413 : 422, e.InnerException?.Message ?? e.Message);
        }
        catch (System.Text.Json.JsonException e)
        {
            await WriteError(ctx, 422, $"body: {e.Message.Split(" Path:")[0]}");
        }
        catch (DbUpdateConcurrencyException)
        {
            await WriteError(ctx, 409, "Dữ liệu vừa được thay đổi ở nơi khác, hãy thử lại");
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: "23505" })
        {
            await WriteError(ctx, 409, "Dữ liệu bị trùng (vừa được lưu ở nơi khác)");
        }
        catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested)
        {
            err = "client_closed";
        }
        catch (Exception e)
        {
            err = $"{e.GetType().Name}: {e.Message}";
            if (err.Length > 300) err = err[..300];
            ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("omini").LogError(e, "unhandled {Path}", p);
            await WriteError(ctx, 500, "Lỗi máy chủ, vui lòng thử lại");
        }
        finally
        {
            if (p.StartsWith("/api/"))
            {
                var ms = (int)sw.ElapsedMilliseconds;
                var status = ctx.Response.StatusCode;
                var ip = ctx.Request.Headers["X-Real-IP"].FirstOrDefault() ?? ctx.Connection.RemoteIpAddress?.ToString();
                if (p.StartsWith("/api/webhooks/"))
                {
                    var lvl = status >= 500 ? LogLevel.Error : status >= 400 ? LogLevel.Warning : LogLevel.Information;
                    OpsLog.Hook("webhook.in", lvl, new
                    {
                        channel = p.Split('/')[3], method = ctx.Request.Method, status, ms,
                        bytes = ctx.Request.ContentLength, ip, error = err,
                        reason = status == 403 ? "sai chữ ký / verify token" : null,
                        ua = Trunc(ctx.Request.Headers.UserAgent.ToString(), 80),
                    });
                }
                else if ((ctx.Request.Method != "GET" || status >= 400 || ms > 1500) && p != "/api/stream"
                         && !(Polls.Any(p.StartsWith) && status < 400 && ms <= 1500))
                {
                    var lvl = status >= 500 ? LogLevel.Error : status >= 400 || ms > 1500 ? LogLevel.Warning : LogLevel.Information;
                    OpsLog.AccessLine(lvl, new { method = ctx.Request.Method, path = Trunc(p, 200), status, ms, ip, error = err, slow = ms > 1500 ? 1 : (int?)null });
                }
            }
        }
    }

    public static string Trunc(string? s, int n) => s is null ? "" : s.Length <= n ? s : s[..n];

    static async Task WriteError(HttpContext ctx, int status, string detail)
    {
        if (ctx.Response.HasStarted) return;
        ctx.Response.Clear();
        ctx.Response.StatusCode = status;
        await ctx.Response.WriteAsJsonAsync(new { detail }, J.Opts);
    }
}

/// <summary>Báo cho realtime-service biết có dữ liệu mới (Redis pub/sub "omini:poke"). Không có Redis thì bỏ qua — realtime vẫn tự kiểm tra mỗi giây.</summary>
public sealed class Poke : IDisposable
{
    public const string Channel = "omini:poke";
    readonly Lazy<ConnectionMultiplexer?> _redis = new(() =>
    {
        var url = Environment.GetEnvironmentVariable("REDIS_URL");
        if (string.IsNullOrWhiteSpace(url)) return null;
        try { return ConnectionMultiplexer.Connect(RedisConfig(url)); } catch { return null; }
    });

    public static ConfigurationOptions RedisConfig(string url)
    {
        var o = ConfigurationOptions.Parse(url.Replace("redis://", ""));
        o.AbortOnConnectFail = false;
        o.ConnectTimeout = 3000;
        return o;
    }

    public void Send(string what = "data")
    {
        try { _redis.Value?.GetSubscriber().Publish(RedisChannel.Literal(Channel), what, CommandFlags.FireAndForget); } catch { }
    }

    public void Dispose()
    {
        if (_redis.IsValueCreated) _redis.Value?.Dispose();
    }
}

/// <summary>Mỗi lệnh gọi API ra ngoài (Zalo, Facebook, WhatsApp, Twilio, Claude...) → connection/channel-api.log (không ghi token/query).</summary>
public sealed class LoggedHandler(string? fixedChannel = null) : DelegatingHandler
{
    public static readonly HttpRequestOptionsKey<string> ChannelKey = new("omini.channel");

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        var ch = fixedChannel ?? (req.Options.TryGetValue(ChannelKey, out var c) ? c : "-");
        var sw = Stopwatch.StartNew();
        var host = req.RequestUri?.Host;
        var path = ServiceDefaults.Trunc(req.RequestUri?.AbsolutePath, 200);
        try
        {
            var resp = await base.SendAsync(req, ct);
            OpsLog.Conn("api.call", (int)resp.StatusCode >= 400 ? LogLevel.Warning : LogLevel.Information,
                new { channel = ch, method = req.Method.Method, host, path, status = (int)resp.StatusCode, ms = sw.ElapsedMilliseconds, bytes_out = req.Content?.Headers.ContentLength });
            return resp;
        }
        catch (Exception e)
        {
            OpsLog.Conn("api.call", LogLevel.Error, new { channel = ch, method = req.Method.Method, host, path, status = "error", ms = sw.ElapsedMilliseconds, error = ServiceDefaults.Trunc($"{e.GetType().Name}: {e.Message}", 300) });
            throw;
        }
    }
}
