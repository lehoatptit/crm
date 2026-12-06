using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Omini.Shared.Data;
using Omini.Shared.Domain;

namespace Omini.Telephony;

/// <summary>Cấu hình tổng đài (bảng system.settings, khóa pbx_*) + các hàm nhận dạng kênh / số điện thoại của Asterisk.</summary>
public sealed record PbxCfg(IReadOnlyDictionary<string, string?> Raw)
{
    public static readonly Dictionary<string, string> Defaults = new()
    {
        ["pbx_enabled"] = "0",
        ["pbx_ami_host"] = "",
        ["pbx_ami_port"] = "5038",
        ["pbx_ami_user"] = "",
        ["pbx_context"] = "from-internal",
        ["pbx_originate_channel"] = "PJSIP/{ext}",
        ["pbx_dial_prefix"] = "",
        ["pbx_ext_maxlen"] = "5",
        ["pbx_wss_url"] = "",
        ["pbx_sip_domain"] = "",
        ["pbx_ice"] = "stun:stun.l.google.com:19302",
        ["pbx_recording_url"] = "",
        ["pbx_recording_user"] = "",
        ["pbx_popup"] = "1",
    };
    public static readonly HashSet<string> Secrets = ["pbx_ami_secret", "pbx_recording_pass"];

    public static async Task<PbxCfg> Load(AppDb db)
    {
        var rows = await db.Settings.AsNoTracking().Where(s => s.Key.StartsWith("pbx_")).ToDictionaryAsync(s => s.Key, s => s.Value);
        foreach (var (k, v) in Defaults)
            if (!rows.TryGetValue(k, out var cur) || cur is null) rows[k] = v;
        return new PbxCfg(rows);
    }

    public string Get(string k) => Raw.Get(k) ?? "";
    public bool Enabled => Get("pbx_enabled") == "1";
    public string Host => Get("pbx_ami_host").Trim();
    public int Port => int.TryParse(Get("pbx_ami_port"), out var p) && p is > 0 and < 65536 ? p : 5038;
    public string User => Get("pbx_ami_user").Trim();
    public string Secret => Get("pbx_ami_secret");
    public bool Configured => Enabled && Host != "" && User != "" && Secret != "";
    public int ExtMaxLen => int.TryParse(Get("pbx_ext_maxlen"), out var n) && n is >= 2 and <= 8 ? n : 5;
    /// <summary>Thay đổi các khóa này thì kết nối AMI phải mở lại.</summary>
    public string ConnKey => $"{Enabled}|{Host}|{Port}|{User}|{Secret}";

    // ------------------------------------------------------------ nhận dạng kênh
    static readonly Regex ChanRe = new(@"^(?:PJSIP|SIP|IAX2|Local|DAHDI|WebRTC)/([^@\-;/]+)", RegexOptions.IgnoreCase);

    /// <summary>"PJSIP/101-0000001a" → "101"; "Local/101@from-queue-00000012;1" → "101"; trunk → tên trunk.</summary>
    public static string? Resource(string? channel) => channel is null ? null : ChanRe.Match(channel) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>Máy lẻ nội bộ: có trong danh sách máy lẻ của CRM, hoặc là số ngắn (≤ pbx_ext_maxlen chữ số).</summary>
    public string? ExtOf(string? channel, ISet<string> known)
    {
        var r = Resource(channel);
        if (r is null) return null;
        if (known.Contains(r)) return r;
        return r.Length <= ExtMaxLen && r.All(char.IsDigit) ? r : null;
    }

    public bool IsExternalNumber(string? s)
    {
        var d = Digits(s);
        return d.Length > ExtMaxLen;
    }

    public static string Digits(string? s) => s is null ? "" : new string(s.Where(char.IsDigit).ToArray());

    /// <summary>Chuẩn hóa số Việt Nam: +84 / 84xxxxxxxxx → 0xxxxxxxxx; bỏ tiền tố gọi ra (vd. 9).</summary>
    public string? NormPhone(string? s, bool stripPrefix = false)
    {
        if (string.IsNullOrWhiteSpace(s) || s.Equals("<unknown>", StringComparison.OrdinalIgnoreCase) || s.Equals("anonymous", StringComparison.OrdinalIgnoreCase)) return null;
        var plus = s.TrimStart().StartsWith('+');
        var d = Digits(s);
        if (d.Length == 0) return null;
        var pre = Digits(Get("pbx_dial_prefix"));
        if (stripPrefix && pre.Length > 0 && d.StartsWith(pre) && d.Length - pre.Length >= 9) d = d[pre.Length..];
        if (d.StartsWith("84") && (plus || d.Length == 11)) d = "0" + d[2..];
        else if (plus) d = "+" + d;
        return d;
    }

    /// <summary>Số khách từ DialString của lệnh Dial ra trunk: "0901234567@trunk", "trunk/0901234567", "PJSIP/0901234567@trunk".</summary>
    public string? FromDialString(string? ds)
    {
        if (string.IsNullOrWhiteSpace(ds)) return null;
        var s = ds.Split('&')[0];
        if (s.Contains('/')) s = s[(s.LastIndexOf('/') + 1)..];
        if (s.StartsWith("sip:", StringComparison.OrdinalIgnoreCase)) s = s[4..];
        if (s.Contains('@')) s = s[..s.IndexOf('@')];
        return IsExternalNumber(s) ? NormPhone(s, true) : null;
    }

    public string OriginateChannel(string ext) => Get("pbx_originate_channel").NullIfEmpty() is { } t && t.Contains("{ext}") ? t.Replace("{ext}", ext) : $"PJSIP/{ext}";

    public string DialNumber(string phone)
    {
        var d = phone.TrimStart().StartsWith('+') ? "+" + Digits(phone) : Digits(phone);
        return Digits(Get("pbx_dial_prefix")) + d;
    }

    /// <summary>9 chữ số cuối — dùng để so khớp số điện thoại bất kể định dạng (0901 234 567 / +84901234567).</summary>
    public static string Tail(string? phone) { var d = Digits(phone); return d.Length > 9 ? d[^9..] : d; }
}
