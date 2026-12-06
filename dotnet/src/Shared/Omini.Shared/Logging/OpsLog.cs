using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Omini.Shared.Data;

namespace Omini.Shared.Logging;

/// <summary>
/// Nhật ký vận hành dạng file — mỗi sự kiện MỘT dòng logfmt, giống hệt bản Python:
/// <code>2026-12-07T02:15:03.120+07:00 INFO  pid=812 event=msg.in session=C12-S3 conv=12 channel=messenger ...</code>
/// LOG_DIR (mặc định /var/log/omini) / chat/conversations.log · chat/agents.log · connection/webhook.log ·
/// connection/channel-api.log · service/service.log · service/error.log · service/access.log.
/// Tự mở lại file sau khi logrotate di chuyển nó. Không bao giờ ném lỗi.
/// </summary>
public static class OpsLog
{
    public const string Chat = "chat/conversations.log", Agents = "chat/agents.log", Webhook = "connection/webhook.log",
        Api = "connection/channel-api.log", Service = "service/service.log", Error = "service/error.log", Access = "service/access.log";

    static readonly ConcurrentDictionary<string, Sink> Sinks = new();
    static readonly int Pid = Environment.ProcessId;
    public static string Dir { get; } = Environment.GetEnvironmentVariable("LOG_DIR") ?? "/var/log/omini";
    public static string ServiceName { get; set; } = Environment.GetEnvironmentVariable("SERVICE_NAME") ?? "omini";

    public static string? TextField(string? text)
    {
        var mode = (Environment.GetEnvironmentVariable("LOG_MESSAGE_TEXT") ?? "short").ToLowerInvariant();
        if (text is null || mode == "off") return null;
        return mode == "full" || text.Length <= 200 ? text : text[..200] + "…";
    }

    public static string Q(object? v)
    {
        var s = Convert.ToString(v, CultureInfo.InvariantCulture) ?? "";
        if (s == "" || s.IndexOfAny([' ', '"', '=', '\t', '\n', '\r']) >= 0)
            s = "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "") + "\"";
        return s;
    }

    public static string Line(string ev, IEnumerable<KeyValuePair<string, object?>> fields)
    {
        var sb = new StringBuilder("event=").Append(ev);
        foreach (var (k, raw) in fields)
        {
            var v = raw;
            if (v is null || v is string { Length: 0 }) continue;
            if (v is DateTime d) v = (d + Clock.Vn).ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) + "+07:00";
            else if (v is bool b) v = b ? 1 : 0;
            sb.Append(' ').Append(k).Append('=').Append(Q(v));
        }
        return sb.ToString();
    }

    public static void Write(string file, LogLevel level, string body)
    {
        try
        {
            var ts = DateTimeOffset.UtcNow.ToOffset(Clock.Vn).ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture);
            var lv = level switch { LogLevel.Critical => "CRITICAL", LogLevel.Error => "ERROR", LogLevel.Warning => "WARNING", LogLevel.Debug => "DEBUG", _ => "INFO" };
            var line = $"{ts} {lv,-5} pid={Pid} svc={ServiceName} {body}";
            Sinks.GetOrAdd(file, f => new Sink(Path.Combine(Dir, f))).Write(line);
            if (level >= LogLevel.Error && file != Error)
                Sinks.GetOrAdd(Error, f => new Sink(Path.Combine(Dir, f))).Write(line);
        }
        catch { /* ghi log không bao giờ làm hỏng yêu cầu */ }
    }

    // ------------------------------------------------ API giống chatlog.py
    public static void Event(string name, Conversation? conv = null, ConversationSession? sess = null, User? user = null,
        LogLevel level = LogLevel.Information, object? kv = null)
    {
        var f = new List<KeyValuePair<string, object?>>();
        if (sess is not null) f.Add(new("session", sess.Code));
        if (conv is not null) f.AddRange([new("conv", conv.Id), new("channel", conv.Channel), new("customer", conv.Name), new("ext", conv.ExternalUserId)]);
        if (user is not null) f.AddRange([new("agent", user.Email), new("agent_id", user.Id)]);
        f.AddRange(Fields(kv));
        Write(Chat, level, Line(name, f));
    }

    public static void Agent(string name, User user, LogLevel level = LogLevel.Information, object? kv = null)
    {
        var f = new List<KeyValuePair<string, object?>> { new("agent", user.Email), new("agent_id", user.Id), new("name", user.Name) };
        f.AddRange(Fields(kv));
        Write(Agents, level, Line(name, f));
    }

    public static void Conn(string name, LogLevel level = LogLevel.Information, object? kv = null) => Write(Api, level, Line(name, Fields(kv)));
    public static void Hook(string name, LogLevel level = LogLevel.Information, object? kv = null) => Write(Webhook, level, Line(name, Fields(kv)));
    public static void AccessLine(LogLevel level, object kv) => Write(Access, level, Line("http", Fields(kv)));

    public static IEnumerable<KeyValuePair<string, object?>> Fields(object? kv)
    {
        if (kv is null) yield break;
        if (kv is IEnumerable<KeyValuePair<string, object?>> d) { foreach (var x in d) yield return x; yield break; }
        foreach (var p in kv.GetType().GetProperties())
            yield return new(p.Name.TrimStart('@'), p.GetValue(kv));
    }

    sealed class Sink(string path)
    {
        StreamWriter? _w;
        DateTime _checked;
        readonly Lock _lock = new();

        public void Write(string line)
        {
            lock (_lock)
            {
                var now = DateTime.UtcNow;
                if (_w is not null && now - _checked > TimeSpan.FromSeconds(5))
                {
                    _checked = now;
                    if (!File.Exists(path)) { _w.Dispose(); _w = null; } // logrotate đã đổi tên file
                }
                if (_w is null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    _w = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete), new UTF8Encoding(false)) { AutoFlush = true };
                    _checked = now;
                }
                _w.WriteLine(line);
            }
        }
    }
}

/// <summary>ILogger → service/service.log (+ service/error.log cho lỗi), ngoài console cho `docker logs`.</summary>
public sealed class OpsLoggerProvider : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new L(categoryName);
    public void Dispose() { }

    sealed class L(string cat) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel l) => l >= LogLevel.Warning || (l >= LogLevel.Information && !cat.StartsWith("Microsoft") && !cat.StartsWith("System"));
        public void Log<TState>(LogLevel l, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> fmt)
        {
            if (!IsEnabled(l)) return;
            var msg = $"logger={OpsLog.Q(cat)} msg={OpsLog.Q(fmt(state, ex))}";
            if (ex is not null) msg += " exc=" + OpsLog.Q(ex.ToString().Replace("\n", " | "));
            OpsLog.Write(OpsLog.Service, l, msg);
        }
    }
}
