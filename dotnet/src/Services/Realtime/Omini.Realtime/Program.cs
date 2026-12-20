// realtime-service: đẩy thông báo thời gian thực cho giao diện CRM qua Server-Sent Events (GET /api/stream).
// Một vòng kiểm tra "chữ ký" dữ liệu mỗi giây (vài truy vấn MAX/COUNT có chỉ mục) khi có người kết nối;
// các service khác gửi "poke" qua Redis (omini:poke) để kiểm tra ngay lập tức.
using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Omini.Shared.Data;
using Omini.Shared.Web;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);
builder.AddOmini("realtime");
builder.Services.AddSingleton<Hub>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Hub>());
var app = builder.Build();
app.UseOmini();

app.MapGet("/api/stream", async (HttpContext ctx, AppDb db, Hub hub, string? token) =>
{
    // EventSource không gửi được header Authorization nên token đi kèm trên URL (chỉ qua HTTPS)
    if (string.IsNullOrEmpty(token)) throw new ApiError(422, "token: Field required");
    var uid = Jwt.Validate(token) ?? throw new ApiError(401, "Phiên đăng nhập hết hạn");
    if (await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == uid) is not { Active: true }) throw new ApiError(401, "Tài khoản không hợp lệ");

    var res = ctx.Response;
    res.ContentType = "text/event-stream";
    res.Headers.CacheControl = "no-cache, no-transform";
    res.Headers["X-Accel-Buffering"] = "no";
    res.Headers.Connection = "keep-alive";
    ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>()?.DisableBuffering();
    var ct = ctx.RequestAborted;
    var q = hub.Subscribe();
    try
    {
        await res.WriteAsync("retry: 3000\nevent: hello\ndata: {}\n\n", ct);
        await res.Body.FlushAsync(ct);
        while (!ct.IsCancellationRequested)
        {
            using var t = CancellationTokenSource.CreateLinkedTokenSource(ct);
            t.CancelAfter(Hub.Heartbeat);
            string msg;
            try
            {
                var ev = await q.Reader.ReadAsync(t.Token);
                msg = $"event: change\ndata: {ev}\n\n";
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { msg = ": ping\n\n"; }
            await res.WriteAsync(msg, ct);
            await res.Body.FlushAsync(ct);
        }
    }
    catch (OperationCanceledException) { }
    catch (IOException) { }
    finally { hub.Unsubscribe(q); }
    return Results.Empty;
});

app.Run();

/// <summary>Theo dõi thay đổi dữ liệu và phát sự kiện "change" cho mọi trình duyệt đang kết nối.</summary>
sealed class Hub(IServiceScopeFactory sf, ILogger<Hub> log) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(20); // để proxy / Nginx không cắt kết nối rảnh

    readonly ConcurrentDictionary<Channel<string>, byte> _subs = new();
    readonly SemaphoreSlim _wake = new(0);
    Dictionary<string, string?> _sig = [];

    public Channel<string> Subscribe()
    {
        var q = Channel.CreateBounded<string>(new BoundedChannelOptions(50) { FullMode = BoundedChannelFullMode.DropWrite });
        _subs[q] = 0;
        Wake();
        return q;
    }

    public void Unsubscribe(Channel<string> q) => _subs.TryRemove(q, out _);

    void Wake() { if (_wake.CurrentCount == 0) _wake.Release(); }

    async Task<Dictionary<string, string?>> Signature()
    {
        await using var scope = sf.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        static string? S(object? v) => v switch { null => null, DateTime d => J.Iso(d), _ => v.ToString() };
        var open = db.Conversations.Where(c => c.Status == "open");
        return new()
        {
            ["msg"] = S(await db.Messages.MaxAsync(m => (int?)m.Id)),
            ["conv"] = S(await db.Conversations.MaxAsync(c => (int?)c.Id)),
            ["assign"] = S(await db.Conversations.MaxAsync(c => c.AssignedAt)),
            ["queue"] = S(await open.CountAsync(c => c.OwnerId == null)),
            ["open"] = S(await open.CountAsync()),
            ["session"] = S(await db.Sessions.MaxAsync(s => (int?)s.Id)),
            ["closed"] = S(await db.Sessions.MaxAsync(s => s.ClosedAt)),
            ["presence"] = S(await db.PresenceLogs.MaxAsync(p => (int?)p.Id)),
            ["internal"] = S(await db.InternalMessages.MaxAsync(m => (int?)m.Id)) + ":" + S(await db.InternalMessages.MaxAsync(m => m.ReactionAt)),
            ["fb"] = S(await db.FbComments.MaxAsync(c => (int?)c.Id)) + ":" + S(await db.FbComments.MaxAsync(c => c.ReactionChangedAt)),
            ["mrx"] = S(await db.Messages.MaxAsync(m => m.ReactionAt)),
            ["survey"] = S(await db.Surveys.MaxAsync(s => s.AnsweredAt)),
            ["call"] = S(await db.Calls.MaxAsync(c => (DateTime?)c.UpdatedAt)),
            // tên / ảnh khách Messenger, Zalo vừa được lấy về (tên tạm "Khách ... #" → tên thật, có ảnh)
            ["prof"] = S(await db.Conversations.Where(c => (c.Channel == "messenger" || c.Channel == "zalo")
                && c.Avatar != null && c.Avatar != "").CountAsync()) + ":" + S(await db.Conversations.Where(c => (c.Channel == "messenger" || c.Channel == "zalo")
                && c.Name != null && !c.Name.StartsWith("Khách ")).CountAsync()),
        };
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var url = Environment.GetEnvironmentVariable("REDIS_URL");
        if (!string.IsNullOrWhiteSpace(url))
            _ = Task.Run(async () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    try
                    {
                        var mux = await ConnectionMultiplexer.ConnectAsync(Poke.RedisConfig(url));
                        await mux.GetSubscriber().SubscribeAsync(RedisChannel.Literal(Poke.Channel), (_, _) => Wake());
                        log.LogInformation("realtime: đã đăng ký Redis {Ch}", Poke.Channel);
                        return;
                    }
                    catch (Exception e)
                    {
                        log.LogWarning("realtime: chưa kết nối được Redis ({Err}), chỉ dùng kiểm tra định kỳ", e.Message);
                        await Task.Delay(TimeSpan.FromSeconds(15), stop).ContinueWith(_ => { });
                    }
                }
            }, stop);

        while (!stop.IsCancellationRequested)
        {
            try { await _wake.WaitAsync(_subs.IsEmpty ? Timeout.InfiniteTimeSpan : Interval, stop); }
            catch (OperationCanceledException) { return; }
            if (_subs.IsEmpty) { _sig = []; continue; }
            Dictionary<string, string?> now;
            try { now = await Signature(); }
            catch (Exception e)
            {
                log.LogError(e, "realtime: lỗi đọc CSDL");
                await Task.Delay(5000, stop).ContinueWith(_ => { });
                continue;
            }
            if (_sig.Count == 0) { _sig = now; continue; } // lần đầu: chỉ ghi nhận trạng thái
            var changed = now.Where(kv => _sig.GetValueOrDefault(kv.Key) != kv.Value).Select(kv => kv.Key).ToList();
            _sig = now;
            if (changed.Count == 0) continue;
            var ev = JsonSerializer.Serialize(new { keys = changed });
            foreach (var q in _subs.Keys) q.Writer.TryWrite(ev);
        }
    }
}
