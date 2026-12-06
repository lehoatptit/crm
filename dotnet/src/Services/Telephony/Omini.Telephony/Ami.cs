using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;

namespace Omini.Telephony;

/// <summary>Một gói tin AMI: các dòng "Khóa: Giá trị" (không phân biệt hoa thường).</summary>
public sealed class AmiMessage : Dictionary<string, string>
{
    public AmiMessage() : base(StringComparer.OrdinalIgnoreCase) { }
    public string? Get(string key) => TryGetValue(key, out var v) ? v : null;
    public string? Event => Get("Event");
    public bool Ok => string.Equals(Get("Response"), "Success", StringComparison.OrdinalIgnoreCase);
    public override string ToString() => string.Join(" ", this.Select(kv => $"{kv.Key}={kv.Value}"));
}

public class AmiException(string msg) : Exception(msg);

/// <summary>
/// Kết nối Asterisk Manager Interface (TCP, mặc định cổng 5038): đăng nhập, gửi lệnh (Action) chờ phản hồi theo ActionID,
/// và nhận luồng sự kiện (Event). Không phụ thuộc thư viện ngoài.
/// </summary>
public sealed class AmiConnection : IAsyncDisposable
{
    readonly TcpClient _tcp = new();
    Stream _stream = Stream.Null;
    StreamReader? _reader;
    readonly SemaphoreSlim _writeLock = new(1, 1);
    readonly ConcurrentDictionary<string, TaskCompletionSource<AmiMessage>> _pending = new();
    readonly ConcurrentDictionary<string, Channel<AmiMessage>> _lists = new();
    readonly Channel<AmiMessage> _events = Channel.CreateBounded<AmiMessage>(new BoundedChannelOptions(10000) { FullMode = BoundedChannelFullMode.DropOldest });
    readonly CancellationTokenSource _cts = new();
    Task? _readLoop;
    long _seq;

    public string Banner { get; private set; } = "";
    public bool Connected => _tcp.Connected && _readLoop is { IsCompleted: false };
    public ChannelReader<AmiMessage> Events => _events.Reader;

    AmiConnection() { }

    public static async Task<AmiConnection> Open(string host, int port, string user, string secret, bool events, TimeSpan timeout, CancellationToken ct = default)
    {
        var c = new AmiConnection();
        try
        {
            using var to = CancellationTokenSource.CreateLinkedTokenSource(ct);
            to.CancelAfter(timeout);
            try { await c._tcp.ConnectAsync(host, port, to.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new AmiException($"Không kết nối được {host}:{port} (hết thời gian chờ)"); }
            catch (SocketException e) { throw new AmiException($"Không kết nối được {host}:{port}: {e.Message}"); }
            c._tcp.NoDelay = true;
            c._stream = c._tcp.GetStream();
            c._reader = new StreamReader(c._stream, new UTF8Encoding(false));
            var banner = await c._reader.ReadLineAsync(to.Token);
            if (banner is null || !banner.Contains("Call Manager", StringComparison.OrdinalIgnoreCase))
                throw new AmiException($"Máy chủ không phải Asterisk AMI (nhận được: {banner?[..Math.Min(banner.Length, 60)]})");
            c.Banner = banner.Trim();
            c._readLoop = Task.Run(() => c.ReadLoop(c._cts.Token));
            var r = await c.Send(new() { ["Action"] = "Login", ["Username"] = user, ["Secret"] = secret, ["Events"] = events ? "on" : "off" }, timeout, ct);
            if (!r.Ok) throw new AmiException($"Đăng nhập AMI thất bại: {r.Get("Message") ?? "sai tài khoản / mật khẩu hoặc IP chưa được phép (permit)"}");
            return c;
        }
        catch
        {
            await c.DisposeAsync();
            throw;
        }
    }

    async Task ReadLoop(CancellationToken ct)
    {
        var msg = new AmiMessage();
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var line = await _reader!.ReadLineAsync(ct);
                if (line is null) break;
                if (line.Length == 0)
                {
                    if (msg.Count > 0) Dispatch(msg);
                    msg = new AmiMessage();
                    continue;
                }
                var i = line.IndexOf(':');
                if (i <= 0) continue; // dòng lạ (vd. "--END COMMAND--")
                var k = line[..i].Trim();
                var v = line[(i + 1)..].Trim();
                // khóa lặp (ChanVariable, Variable...) — nối lại bằng dấu phẩy
                msg[k] = msg.TryGetValue(k, out var old) ? old + "," + v : v;
            }
        }
        catch (Exception) when (ct.IsCancellationRequested) { }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        finally
        {
            foreach (var (_, t) in _pending) t.TrySetException(new AmiException("Mất kết nối AMI"));
            foreach (var (_, l) in _lists) l.Writer.TryComplete();
            _events.Writer.TryComplete();
        }
    }

    void Dispatch(AmiMessage m)
    {
        var id = m.Get("ActionID");
        if (m.Event is not null)
        {
            if (id is not null && _lists.TryGetValue(id, out var list))
            {
                list.Writer.TryWrite(m);
                if (m.Event.EndsWith("Complete", StringComparison.OrdinalIgnoreCase)) list.Writer.TryComplete();
                return;
            }
            _events.Writer.TryWrite(m);
            return;
        }
        if (id is not null && _pending.TryRemove(id, out var tcs)) tcs.TrySetResult(m);
    }

    async Task Write(AmiMessage action, CancellationToken ct)
    {
        var sb = new StringBuilder();
        foreach (var (k, v) in action)
            foreach (var part in k.Equals("Variable", StringComparison.OrdinalIgnoreCase) ? v.Split('\n') : [v])
                sb.Append(k).Append(": ").Append(part.Replace("\r", "").Replace("\n", " ")).Append("\r\n");
        sb.Append("\r\n");
        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        await _writeLock.WaitAsync(ct);
        try { await _stream.WriteAsync(bytes, ct); await _stream.FlushAsync(ct); }
        finally { _writeLock.Release(); }
    }

    /// <summary>Gửi một Action và chờ gói "Response" có cùng ActionID.</summary>
    public async Task<AmiMessage> Send(AmiMessage action, TimeSpan timeout, CancellationToken ct = default)
    {
        var id = action.Get("ActionID") ?? $"omini-{Interlocked.Increment(ref _seq)}";
        action["ActionID"] = id;
        var tcs = new TaskCompletionSource<AmiMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        try
        {
            await Write(action, ct);
            using var to = CancellationTokenSource.CreateLinkedTokenSource(ct);
            to.CancelAfter(timeout);
            try { return await tcs.Task.WaitAsync(to.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new AmiException($"Tổng đài không phản hồi lệnh {action.Get("Action")}"); }
        }
        finally { _pending.TryRemove(id, out _); }
    }

    /// <summary>Lệnh trả về danh sách sự kiện (vd. CoreShowChannels) — gom tới sự kiện "...Complete".</summary>
    public async Task<List<AmiMessage>> SendList(AmiMessage action, TimeSpan timeout, CancellationToken ct = default)
    {
        var id = $"omini-{Interlocked.Increment(ref _seq)}";
        action["ActionID"] = id;
        var ch = Channel.CreateUnbounded<AmiMessage>();
        _lists[id] = ch;
        try
        {
            var r = await Send(action, timeout, ct);
            if (!r.Ok) throw new AmiException(r.Get("Message") ?? "Lệnh bị từ chối");
            var res = new List<AmiMessage>();
            using var to = CancellationTokenSource.CreateLinkedTokenSource(ct);
            to.CancelAfter(timeout);
            await foreach (var m in ch.Reader.ReadAllAsync(to.Token))
                if (!m.Event!.EndsWith("Complete", StringComparison.OrdinalIgnoreCase)) res.Add(m);
            return res;
        }
        finally { _lists.TryRemove(id, out _); }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_tcp.Connected && _readLoop is { IsCompleted: false })
                await Send(new() { ["Action"] = "Logoff" }, TimeSpan.FromSeconds(1));
        }
        catch { /* đóng kết nối không bao giờ ném lỗi */ }
        _cts.Cancel();
        _tcp.Dispose();
        if (_readLoop is not null) await _readLoop.ContinueWith(_ => { });
        _cts.Dispose();
    }
}
