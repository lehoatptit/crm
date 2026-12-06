using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Omini.Conversations;
using Omini.Shared.Data;
using Omini.Shared.Domain;
using Omini.Shared.Logging;
using Omini.Shared.Web;

namespace Omini.Telephony;

/// <summary>
/// Giữ MỘT kết nối AMI tới tổng đài (khóa advisory PostgreSQL — chạy nhiều bản telephony vẫn chỉ một bản theo dõi),
/// gom các kênh cùng Linkedid thành một cuộc gọi: đổ chuông (popup) → nghe máy → kết thúc (ghi âm, thời lượng),
/// rồi ghi vào hội thoại / case kênh "call".
/// </summary>
public sealed class Tracker(IServiceScopeFactory sf, ILogger<Tracker> log, Poke pk) : BackgroundService
{
    const long LockKey = 0x6F6D6E6963616C6C; // "omnicall"
    static readonly TimeSpan Housekeep = TimeSpan.FromSeconds(15);
    static readonly bool RawLog = Environment.GetEnvironmentVariable("AMI_LOG_EVENTS") == "1";
    const string AmiLog = "connection/ami.log";

    sealed class Live
    {
        public string Linkedid = "";
        public readonly HashSet<string> Chans = [];
        public readonly HashSet<string> Ringing = [];
        public string Dir = "?";            // ? (máy lẻ gọi, chưa rõ đi đâu) | in | out
        public string? OriginExt;
        public string? Candidate;           // số máy lẻ bấm (Exten của kênh đầu)
        public string? LastDialStatus;
        public bool DialedOut;
        public DateTime Started = Clock.Now;
        public string? Recording;           // tên tệp ghi âm (có thể đến trước khi biết là gọi ra)
        public Call? Call;
    }

    readonly Dictionary<string, Live> _live = [];
    HashSet<string> _known = [];
    Dictionary<string, int> _extUser = [];
    DateTime _extAt = DateTime.MinValue;
    PbxCfg _cfg = new(new Dictionary<string, string?>());
    string? _statusJson;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        NpgsqlConnection? lockConn = null;
        while (!stop.IsCancellationRequested && lockConn is null)
        {
            try
            {
                var c = new NpgsqlConnection(ServiceDefaults.ConnectionString());
                await c.OpenAsync(stop);
                await using var cmd = new NpgsqlCommand($"SELECT pg_try_advisory_lock({LockKey})", c);
                if ((bool)(await cmd.ExecuteScalarAsync(stop))!) lockConn = c;
                else await c.DisposeAsync();
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e) { log.LogWarning("telephony lock: {Err}", e.Message); }
            if (lockConn is null) await Task.Delay(TimeSpan.FromSeconds(30), stop).ContinueWith(_ => { });
        }
        if (lockConn is null) return;
        log.LogInformation("telephony.tracker start (giữ khóa theo dõi tổng đài)");
        var backoff = 5;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await using (var s = sf.CreateAsyncScope()) _cfg = await PbxCfg.Load(s.ServiceProvider.GetRequiredService<AppDb>());
                if (!_cfg.Configured)
                {
                    await SetStatus(false, null, _cfg.Enabled ? "Chưa nhập đủ địa chỉ / tài khoản AMI" : "Chưa bật kết nối tổng đài");
                    await KeepAlive(lockConn, stop);
                    await Task.Delay(Housekeep, stop);
                    continue;
                }
                try
                {
                    await using var ami = await AmiConnection.Open(_cfg.Host, _cfg.Port, _cfg.User, _cfg.Secret, true, TimeSpan.FromSeconds(10), stop);
                    backoff = 5;
                    await SetStatus(true, ami.Banner, null);
                    OpsLog.Conn("ami.connect", kv: new { channel = "call", host = _cfg.Host, port = _cfg.Port, banner = ami.Banner });
                    await Resync(ami, stop);
                    await Pump(ami, lockConn, stop);
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
                catch (Exception e) when (e is AmiException or IOException or System.Net.Sockets.SocketException)
                {
                    await SetStatus(false, null, e.Message);
                    OpsLog.Conn("ami.disconnect", LogLevel.Warning, new { channel = "call", host = _cfg.Host, error = e.Message.Trunc(300), retry_sec = backoff });
                    await Task.Delay(TimeSpan.FromSeconds(backoff), stop).ContinueWith(_ => { });
                    backoff = Math.Min(backoff * 2, 60);
                }
            }
        }
        catch (OperationCanceledException) { }
        finally { await lockConn.DisposeAsync(); }
    }

    static async Task KeepAlive(NpgsqlConnection c, CancellationToken ct)
    {
        await using var ping = new NpgsqlCommand("SELECT 1", c);
        await ping.ExecuteScalarAsync(ct);
    }

    /// <summary>Đọc sự kiện; mỗi 15 giây: ping AMI, giữ khóa CSDL, dọn cuộc gọi treo, kiểm tra đổi cấu hình.</summary>
    async Task Pump(AmiConnection ami, NpgsqlConnection lockConn, CancellationToken stop)
    {
        var next = DateTime.UtcNow + Housekeep;
        while (!stop.IsCancellationRequested)
        {
            var wait = next - DateTime.UtcNow;
            if (wait > TimeSpan.Zero)
            {
                using var to = CancellationTokenSource.CreateLinkedTokenSource(stop);
                to.CancelAfter(wait);
                AmiMessage? ev = null;
                try { ev = await ami.Events.ReadAsync(to.Token); }
                catch (OperationCanceledException) when (!stop.IsCancellationRequested) { }
                catch (System.Threading.Channels.ChannelClosedException) { throw new AmiException("Tổng đài đóng kết nối AMI"); }
                if (ev is not null)
                {
                    try { await Handle(ev); }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        log.LogError(e, "ami event {Ev} failed", ev.Event);
                        OpsLog.Write(AmiLog, LogLevel.Error, $"event=ami.error ev={ev.Event} error={OpsLog.Q(e.Message.Trunc(300))}");
                    }
                    continue;
                }
            }
            next = DateTime.UtcNow + Housekeep;
            var pong = await ami.Send(new() { ["Action"] = "Ping" }, TimeSpan.FromSeconds(10), stop);
            if (!pong.Ok) throw new AmiException("Tổng đài không trả lời Ping");
            await KeepAlive(lockConn, stop);
            await Sweep();
            await using var s = sf.CreateAsyncScope();
            var cfg = await PbxCfg.Load(s.ServiceProvider.GetRequiredService<AppDb>());
            if (cfg.ConnKey != _cfg.ConnKey) { log.LogInformation("pbx: cấu hình AMI thay đổi — kết nối lại"); return; }
            _cfg = cfg;
        }
    }

    // ================================================================= trạng thái kết nối (system.settings.pbx_status)
    async Task SetStatus(bool connected, string? banner, string? error)
    {
        var key = $"{connected}|{error}";
        if (_statusJson == key) return;
        _statusJson = key;
        var json = JsonSerializer.Serialize(new { connected, banner, error, since = J.Iso(Clock.Now) });
        try
        {
            await using var s = sf.CreateAsyncScope();
            var db = s.ServiceProvider.GetRequiredService<AppDb>();
            await SettingsStore.Set(db, "pbx_status", json);
            await db.SaveChangesAsync();
        }
        catch (Exception e) { log.LogWarning("pbx status: {Err}", e.Message); }
    }

    // ================================================================= máy lẻ ↔ nhân viên
    async Task RefreshExtensions(bool force = false)
    {
        if (!force && DateTime.UtcNow - _extAt < TimeSpan.FromSeconds(60)) return;
        await using var s = sf.CreateAsyncScope();
        var db = s.ServiceProvider.GetRequiredService<AppDb>();
        var rows = await db.PbxExtensions.AsNoTracking().ToListAsync();
        _known = rows.Select(r => r.Extension).ToHashSet();
        _extUser = rows.GroupBy(r => r.Extension).ToDictionary(g => g.Key, g => g.First().UserId);
        _extAt = DateTime.UtcNow;
    }

    int? UserOf(string? ext) => ext is not null && _extUser.TryGetValue(ext, out var u) ? u : null;
    string? Ext(string? channel) => _cfg.ExtOf(channel, _known);

    // ================================================================= lưu cuộc gọi
    async Task Save(Call c, string? poke = "call")
    {
        c.UpdatedAt = Clock.Now;
        await using var s = sf.CreateAsyncScope();
        var db = s.ServiceProvider.GetRequiredService<AppDb>();
        if (c.Id == 0) db.Calls.Add(c); else db.Calls.Update(c);
        await db.SaveChangesAsync();
        if (poke is not null) pk.Send(poke);
    }

    static string? CleanName(string? name, string? num) =>
        string.IsNullOrWhiteSpace(name) || name.Equals("<unknown>", StringComparison.OrdinalIgnoreCase) || name == num ? null : name.Trunc(200);

    Live Ensure(AmiMessage e, string linkedid)
    {
        if (_live.TryGetValue(linkedid, out var lc)) return lc;
        lc = new Live { Linkedid = linkedid };
        _live[linkedid] = lc;
        return lc;
    }

    // ================================================================= xử lý sự kiện
    async Task Handle(AmiMessage e)
    {
        if (RawLog) OpsLog.Write(AmiLog, LogLevel.Debug, "event=ami.raw " + string.Join(" ", e.Select(kv => $"{kv.Key}={OpsLog.Q(kv.Value)}")));
        var L = e.Get("Linkedid") ?? e.Get("Uniqueid");
        if (L is null) return;
        switch (e.Event)
        {
            case "Newchannel": await OnNewchannel(e, L); break;
            case "DialBegin": await OnDialBegin(e, L); break;
            case "DialEnd": await OnDialEnd(e, L); break;
            case "BridgeEnter": await OnBridgeEnter(e, L); break;
            case "AgentConnect": await OnAgentConnect(e, L); break;
            case "QueueCallerJoin":
                if (_live.TryGetValue(L, out var q) && q.Call is { } qc && qc.Queue is null) { qc.Queue = e.Get("Queue")?.Trunc(60); await Save(qc, null); }
                break;
            case "VarSet": OnVarSet(e, L); break;
            case "Hangup": await OnHangup(e, L); break;
        }
    }

    async Task OnNewchannel(AmiMessage e, string L)
    {
        var ch = e.Get("Channel");
        if (ch is null) return;
        var isNew = !_live.ContainsKey(L);
        var lc = Ensure(e, L);
        lc.Chans.Add(ch);
        if (!isNew) return;
        await RefreshExtensions();
        Call? pre = null;
        if (L.StartsWith("omini-"))
        {   // cuộc gọi do CRM tạo (click-to-call) đã có sẵn bản ghi
            await using var s = sf.CreateAsyncScope();
            pre = await s.ServiceProvider.GetRequiredService<AppDb>().Calls.AsNoTracking().FirstOrDefaultAsync(c => c.Linkedid == L);
        }
        if (pre is not null)
        {
            lc.Call = pre; lc.Dir = "out"; lc.OriginExt = pre.Extension; lc.Started = pre.StartedAt;
            return;
        }
        var ext = Ext(ch);
        if (ext is not null)
        {
            lc.Dir = "?"; lc.OriginExt = ext;
            var exten = e.Get("Exten");
            lc.Candidate = _cfg.IsExternalNumber(exten) ? _cfg.NormPhone(exten, true) : null;
            return;
        }
        // kênh đầu tiên không phải máy lẻ → khách gọi vào qua trunk
        lc.Dir = "in";
        var num = e.Get("CallerIDNum");
        var exten2 = e.Get("Exten");
        lc.Call = new Call
        {
            Linkedid = L.Trunc(150), Direction = "in", State = "ringing", Phone = _cfg.NormPhone(num), CallerName = CleanName(e.Get("CallerIDName"), num),
            Did = exten2 is { Length: > 0 } && exten2 != "s" ? exten2.Trunc(40) : null, StartedAt = Clock.Now,
        };
        await Link(lc.Call);
        await Save(lc.Call);
        OpsLog.Write(AmiLog, LogLevel.Information, $"event=call.start call={lc.Call.Id} dir=in phone={OpsLog.Q(lc.Call.Phone)} did={OpsLog.Q(lc.Call.Did)} linkedid={L}");
    }

    /// <summary>Gắn sẵn khách hàng / khách tiềm năng / hội thoại theo số điện thoại (để popup hiện tên khách ngay khi đổ chuông).</summary>
    async Task Link(Call c)
    {
        if (string.IsNullOrEmpty(c.Phone)) return;
        await using var s = sf.CreateAsyncScope();
        var core = s.ServiceProvider.GetRequiredService<OmniCore>();
        var (cu, ld, conv) = await core.FindByPhone(c.Phone);
        c.CustomerId ??= cu?.Id ?? conv?.CustomerId;
        c.LeadId ??= c.CustomerId is null ? ld?.Id ?? conv?.LeadId : null;
        c.ConversationId ??= conv?.Id;
    }

    async Task OnDialBegin(AmiMessage e, string L)
    {
        if (!_live.ContainsKey(L)) // bỏ lỡ Newchannel (vd. vừa kết nối lại): dựng từ thông tin kênh gọi
            await OnNewchannel(e, L);
        var lc = _live[L];
        var dest = e.Get("DestChannel");
        if (dest is not null) lc.Chans.Add(dest);
        var destExt = Ext(dest);
        if (destExt is not null)
        {
            if (lc.Dir == "in" && lc.Call is { } c && c.AnsweredAt is null && lc.Ringing.Add(destExt))
            {
                c.RingingExts = string.Join(",", lc.Ringing).Trunc(200);
                await Save(c);
            }
            return; // máy lẻ gọi máy lẻ: nội bộ, không ghi
        }
        if (lc.Dir is "?" or "out")
        {   // gọi ra ngoài qua trunk
            var num = _cfg.FromDialString(e.Get("DialString")) ?? lc.Candidate ??
                      (_cfg.IsExternalNumber(e.Get("DestExten")) ? _cfg.NormPhone(e.Get("DestExten"), true) : null);
            lc.DialedOut = true;
            if (lc.Call is null)
            {
                lc.Call = new Call
                {
                    Linkedid = L.Trunc(150), Direction = "out", State = "ringing", Phone = num, Extension = lc.OriginExt,
                    AgentId = UserOf(lc.OriginExt), StartedAt = lc.Started, Recording = lc.Recording,
                };
                await Link(lc.Call);
                lc.Dir = "out";
                await Save(lc.Call);
                OpsLog.Write(AmiLog, LogLevel.Information, $"event=call.start call={lc.Call.Id} dir=out phone={OpsLog.Q(num)} ext={lc.OriginExt} linkedid={L}");
            }
            else
            {
                lc.Call.Phone ??= num;
                lc.Call.State = "ringing";
                await Save(lc.Call);
            }
        }
    }

    async Task OnDialEnd(AmiMessage e, string L)
    {
        if (!_live.TryGetValue(L, out var lc) || lc.Call is not { } c) return;
        var status = e.Get("DialStatus") ?? "";
        var destExt = Ext(e.Get("DestChannel"));
        if (destExt is not null && lc.Dir == "in")
        {
            lc.Ringing.Remove(destExt);
            if (status == "ANSWER") await Answer(lc, destExt);
            else if (c.AnsweredAt is null)
            {
                c.RingingExts = lc.Ringing.Count > 0 ? string.Join(",", lc.Ringing) : null;
                await Save(c);
            }
        }
        else if (destExt is null && lc.Dir == "out")
        {
            lc.LastDialStatus = status;
            if (status == "ANSWER") await Answer(lc, lc.OriginExt);
        }
    }

    async Task OnBridgeEnter(AmiMessage e, string L)
    {
        if (!_live.TryGetValue(L, out var lc) || lc.Call is not { AnsweredAt: null }) return;
        var ext = Ext(e.Get("Channel"));
        if (lc.Dir == "in" && ext is not null) await Answer(lc, ext);
        else if (lc.Dir == "out" && ext is null && lc.DialedOut) await Answer(lc, lc.OriginExt);
    }

    async Task OnAgentConnect(AmiMessage e, string L)
    {
        if (!_live.TryGetValue(L, out var lc) || lc.Call is not { } c) return;
        c.Queue ??= e.Get("Queue")?.Trunc(60);
        var ext = Ext(e.Get("DestChannel")) ?? Ext(e.Get("Interface")) ?? Ext(e.Get("MemberName"));
        if (lc.Dir == "in" && ext is not null && c.AnsweredAt is null) await Answer(lc, ext);
    }

    void OnVarSet(AmiMessage e, string L)
    {
        if (!_live.TryGetValue(L, out var lc)) return;
        var name = e.Get("Variable");
        var val = e.Get("Value");
        if (string.IsNullOrWhiteSpace(val)) return;
        if (string.Equals(name, "MIXMONITOR_FILENAME", StringComparison.OrdinalIgnoreCase)) lc.Recording = val.Trunc(500);
        else if (string.Equals(name, "CALLFILENAME", StringComparison.OrdinalIgnoreCase) && lc.Recording is null) lc.Recording = val.Trunc(500); // FreePBX: tên tệp chưa có đuôi
        else return;
        if (lc.Call is { } c) c.Recording = lc.Recording;
    }

    async Task Answer(Live lc, string? ext)
    {
        var c = lc.Call!;
        if (c.AnsweredAt is not null) return;
        c.AnsweredAt = Clock.Now;
        c.State = "talking";
        c.Extension = ext ?? c.Extension;
        c.AgentId = UserOf(ext) ?? c.AgentId;
        c.RingingExts = null;
        lc.Ringing.Clear();
        await Save(c);
        OpsLog.Write(AmiLog, LogLevel.Information, $"event=call.answer call={c.Id} dir={c.Direction} ext={c.Extension} agent={c.AgentId}");
    }

    async Task OnHangup(AmiMessage e, string L)
    {
        if (!_live.TryGetValue(L, out var lc)) return;
        lc.Chans.Remove(e.Get("Channel") ?? "");
        if (lc.Call is { } c && e.Get("Cause-txt") is { Length: > 0 } cause && (c.HangupCause is null || Ext(e.Get("Channel")) is null))
            c.HangupCause = cause.Trunc(60);
        if (lc.Chans.Count == 0) await Finish(lc);
    }

    async Task Finish(Live lc, string? note = null)
    {
        _live.Remove(lc.Linkedid);
        if (lc.Call is not { } c) return; // gọi nội bộ giữa các máy lẻ
        c.Recording ??= lc.Recording;
        var now = Clock.Now;
        c.EndedAt = now;
        c.State = "ended";
        c.RingingExts = null;
        c.RingSec = (int)Math.Max(0, ((c.AnsweredAt ?? now) - c.StartedAt).TotalSeconds);
        c.TalkSec = c.AnsweredAt is { } a ? (int)Math.Max(0, (now - a).TotalSeconds) : 0;
        c.Result = c.AnsweredAt is not null ? "answered"
            : c.Direction == "in" ? "missed"
            : lc.LastDialStatus switch { "BUSY" => "busy", "CHANUNAVAIL" or "CONGESTION" => "failed", _ => "noanswer" };
        if (note is not null) c.Note ??= note;
        else if (c.Direction == "out" && !lc.DialedOut && c.AnsweredAt is null && c.Extension is not null)
            c.Note ??= $"Máy lẻ {c.Extension} không nhấc máy";
        await using (var s = sf.CreateAsyncScope())
        {
            var core = s.ServiceProvider.GetRequiredService<OmniCore>();
            if (c.Id == 0) core.Db.Calls.Add(c); else core.Db.Calls.Update(c);
            c.UpdatedAt = now;
            await core.Db.SaveChangesAsync();
            try { await core.RecordCall(c); }
            catch (Exception ex) { log.LogError(ex, "record call {Id} failed", c.Id); }
        }
        pk.Send("call");
        OpsLog.Write(AmiLog, LogLevel.Information,
            $"event=call.end call={c.Id} dir={c.Direction} result={c.Result} phone={OpsLog.Q(c.Phone)} ext={c.Extension} ring_sec={c.RingSec} talk_sec={c.TalkSec} recording={OpsLog.Q(c.Recording)} conv={c.ConversationId}");
    }

    // ================================================================= đồng bộ sau khi (re)connect + dọn dẹp
    async Task Resync(AmiConnection ami, CancellationToken ct)
    {
        await RefreshExtensions(true);
        var chans = await ami.SendList(new() { ["Action"] = "CoreShowChannels" }, TimeSpan.FromSeconds(15), ct);
        var byLinked = chans.GroupBy(c => c.Get("Linkedid") ?? c.Get("Uniqueid") ?? "").ToDictionary(g => g.Key, g => g.Select(c => c.Get("Channel") ?? "").ToList());
        List<Call> open;
        await using (var s = sf.CreateAsyncScope())
            open = await s.ServiceProvider.GetRequiredService<AppDb>().Calls.AsNoTracking().Where(c => c.State != "ended").ToListAsync(ct);
        _live.Clear();
        foreach (var c in open)
        {
            var lc = new Live { Linkedid = c.Linkedid, Call = c, Dir = c.Direction, OriginExt = c.Extension, Started = c.StartedAt, DialedOut = c.State != "dialing" };
            if (byLinked.TryGetValue(c.Linkedid, out var list)) { foreach (var ch in list) lc.Chans.Add(ch); _live[c.Linkedid] = lc; }
            else if (c.State != "dialing" || Clock.Now - c.StartedAt > TimeSpan.FromSeconds(90)) await Finish(lc, "Kết thúc khi mất kết nối tổng đài");
        }
        log.LogInformation("pbx resync: {Ch} kênh đang hoạt động, {Open} cuộc gọi đang theo dõi", chans.Count, _live.Count);
    }

    async Task Sweep()
    {
        await RefreshExtensions();
        List<Call> stale;
        var cut = Clock.Now - TimeSpan.FromSeconds(90);
        await using (var s = sf.CreateAsyncScope())
            stale = await s.ServiceProvider.GetRequiredService<AppDb>().Calls.AsNoTracking()
                .Where(c => c.State == "dialing" && c.StartedAt < cut).ToListAsync();
        foreach (var c in stale.Where(c => !_live.ContainsKey(c.Linkedid)))
            await Finish(new Live { Linkedid = c.Linkedid, Call = c, Dir = "out", OriginExt = c.Extension }, "Tổng đài không gọi được máy lẻ");
    }
}
