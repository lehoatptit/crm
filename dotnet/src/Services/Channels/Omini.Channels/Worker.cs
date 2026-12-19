using Npgsql;
using Omini.Conversations;
using Omini.Shared.Domain;
using Omini.Shared.Logging;
using Omini.Shared.Web;

namespace Omini.Channels;

/// <summary>
/// Việc nền: phân bổ định kỳ (20 giây) + lấy email IMAP (mỗi 60 giây).
/// Chỉ MỘT bản sao channel-connector chạy việc này nhờ khóa advisory của PostgreSQL (an toàn khi scale nhiều container).
/// </summary>
public sealed class Worker(IServiceScopeFactory sf, ILogger<Worker> log) : BackgroundService
{
    const long LockKey = 0x0_6D_69_6E_69; // "omini"

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        NpgsqlConnection? lockConn = null;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                lockConn = new NpgsqlConnection(ServiceDefaults.ConnectionString());
                await lockConn.OpenAsync(stop);
                await using var cmd = new NpgsqlCommand($"SELECT pg_try_advisory_lock({LockKey})", lockConn);
                if ((bool)(await cmd.ExecuteScalarAsync(stop))!) break;
                await lockConn.DisposeAsync();
                lockConn = null;
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e)
            {
                log.LogWarning("worker lock: {Err}", e.Message);
                if (lockConn is not null) await lockConn.DisposeAsync();
                lockConn = null;
            }
            await Task.Delay(TimeSpan.FromSeconds(30), stop).ContinueWith(_ => { });
        }
        if (lockConn is null) return;
        log.LogInformation("worker.start (giữ khóa nền)");
        var n = 0;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await using (var scope = sf.CreateAsyncScope())
                {
                    var core = scope.ServiceProvider.GetRequiredService<OmniCore>();
                    try
                    {
                        var r = await core.Tick();
                        await core.Db.SaveChangesAsync(stop);
                        if (r.Values.Any(v => v != 0))
                        {
                            log.LogInformation("worker.tick {Res}", string.Join(" ", r.Select(kv => $"{kv.Key}={kv.Value}")));
                            core.Poke.Send("tick");
                        }
                        // bài Fanpage đến giờ hẹn đăng
                        try { var pub = await core.RunScheduledPosts(); if (pub > 0) log.LogInformation("fanpage.scheduled published={N}", pub); }
                        catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning("fanpage schedule failed: {Err}", e.Message); }
                        // 10 giây/lần: bài viết, bình luận, cảm xúc Fanpage và tin nhắn Messenger mới (bù khi webhook chưa bật / bị lỡ)
                        try { await core.PollFacebook(TimeSpan.FromSeconds(9)); }
                        catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning("fb poll failed: {Err}", e.Message); }
                        try { await core.PollMessenger(TimeSpan.FromSeconds(9)); await core.Db.SaveChangesAsync(stop); }
                        catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning("messenger poll failed: {Err}", e.Message); }
                        if (n % 6 == 1) // ~1 phút/lần: tự lấy tên & ảnh khách Messenger/Zalo còn thiếu
                        {
                            try
                            {
                                var got = await core.SweepProfiles();
                                if (got > 0) log.LogInformation("profile.sweep updated={N}", got);
                            }
                            catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning("profile sweep failed: {Err}", e.Message); }
                        }
                        if (n % 6 == 0)
                        {
                            try
                            {
                                var got = await core.EmailFetch();
                                await core.Db.SaveChangesAsync(stop);
                                if (got > 0) OpsLog.Conn("email.fetch", kv: new { channel = "email", proto = "imap", new_messages = got });
                            }
                            catch (Exception e) when (e is not OperationCanceledException)
                            {
                                log.LogWarning("email fetch failed: {Err}", e.Message);
                                OpsLog.Conn("api.call", LogLevel.Error, new { channel = "email", proto = "imap", status = "error", error = $"{e.GetType().Name}: {e.Message}".Trunc(300) });
                            }
                        }
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        log.LogError(e, "background tick failed");
                    }
                }
                n++;
                // giữ kết nối khóa còn sống
                await using (var ping = new NpgsqlCommand("SELECT 1", lockConn)) await ping.ExecuteScalarAsync(stop);
                await Task.Delay(TimeSpan.FromSeconds(10), stop);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            log.LogError(e, "worker stopped — sẽ khởi động lại cùng container");
            throw;
        }
        finally { await lockConn.DisposeAsync(); }
    }
}
