using Microsoft.EntityFrameworkCore;
using Omini.Shared.Data;

namespace Omini.Shared.Domain;

/// <summary>Bảng system.settings (key/value) — cấu hình kênh, phân bổ, phiếu hỗ trợ, khảo sát, AI.</summary>
public static class SettingsStore
{
    public static async Task<Dictionary<string, string?>> All(AppDb db) =>
        await db.Settings.AsNoTracking().ToDictionaryAsync(s => s.Key, s => s.Value);

    public static async Task Set(AppDb db, string key, string? value)
    {
        var row = db.Settings.Local.FirstOrDefault(s => s.Key == key) ?? await db.Settings.FindAsync(key);
        if (row is null) db.Settings.Add(new Setting { Key = key, Value = value });
        else row.Value = value;
    }

    public static string? Get(this IReadOnlyDictionary<string, string?> c, string k) => c.TryGetValue(k, out var v) ? v : null;
    public static string Or(this IReadOnlyDictionary<string, string?> c, string k, string dflt) => c.Get(k) is { Length: > 0 } v ? v : dflt;
    public static bool On(this IReadOnlyDictionary<string, string?> c, string k) => c.Get(k) == "1";
}

/// <summary>Cấu hình phân bổ (routing.DEFAULTS + cases.DEFAULTS của bản Python).</summary>
public static class RoutingCfg
{
    public static readonly Dictionary<string, string> Defaults = new()
    {
        ["routing_mode"] = "claim",
        ["routing_enabled"] = "1",
        ["routing_strategy"] = "least_active",
        ["routing_skills"] = "1",
        ["routing_last_agent"] = "1",
        ["routing_vip"] = "1",
        ["routing_require_online"] = "1",
        ["sla_minutes"] = "15",
        ["sla_vip_minutes"] = "5",
        ["reassign_minutes"] = "10",
        ["reassign_offline"] = "1",
        ["presence_timeout"] = "3",
        ["bh_enabled"] = "0",
        ["bh_days"] = "1,2,3,4,5,6",
        ["bh_start"] = "08:00",
        ["bh_end"] = "17:30",
        ["bh_offhours_route"] = "0",
        ["bh_message"] = "Cảm ơn anh/chị đã liên hệ! Hiện đã ngoài giờ làm việc, chúng em sẽ phản hồi ngay khi vào ca ạ.",
        ["auto_close_hours"] = "0",
        // phiếu hỗ trợ + khảo sát
        ["ticket_note_required"] = "1",
        ["ticket_categories"] = "Tư vấn sản phẩm,Báo giá / đặt hàng,Hỗ trợ kỹ thuật,Bảo hành / đổi trả,Khiếu nại,Khác",
        ["survey_enabled"] = "1",
        ["survey_on_auto_close"] = "0",
        ["survey_hours"] = "48",
        ["survey_text"] = "Cảm ơn anh/chị đã liên hệ với chúng tôi. Anh/chị vui lòng đánh giá mức độ hài lòng với hỗ trợ của " +
                          "{ten_nhan_vien} bằng cách trả lời một số từ 1 đến 5 (5 = rất hài lòng){lien_ket}.",
        ["survey_thanks"] = "Cảm ơn anh/chị đã đánh giá! Ý kiến của anh/chị giúp chúng tôi phục vụ tốt hơn.",
    };

    public static readonly Dictionary<string, string> Strategies = new()
    {
        ["round_robin"] = "Luân phiên", ["least_active"] = "Ít tương tác nhất", ["longest_idle"] = "Rảnh lâu nhất",
    };

    public static async Task<Dictionary<string, string?>> Load(AppDb db)
    {
        var keys = Defaults.Keys.ToList();
        var rows = await db.Settings.AsNoTracking().Where(s => keys.Contains(s.Key)).ToDictionaryAsync(s => s.Key, s => s.Value);
        return Defaults.ToDictionary(kv => kv.Key, kv => rows.TryGetValue(kv.Key, out var v) && v is not null ? v : kv.Value);
    }

    public static int Int(IReadOnlyDictionary<string, string?> c, string k)
    {
        var v = c.Get(k);
        if (string.IsNullOrEmpty(v)) return 0;
        return int.TryParse(v, out var i) ? i : int.Parse(Defaults[k]);
    }

    public static bool ClaimMode(IReadOnlyDictionary<string, string?> c) => (c.Get("routing_mode") ?? "claim") == "claim";

    public static bool InBusinessHours(IReadOnlyDictionary<string, string?> c, DateTime? at = null)
    {
        if (c.Get("bh_enabled") != "1") return true;
        var local = (at ?? Clock.Now) + Clock.Vn;
        var days = (c.Get("bh_days") ?? "").Split(',').Select(d => d.Trim()).Where(d => d.Length > 0 && d.All(char.IsDigit)).Select(int.Parse).ToHashSet();
        var iso = local.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)local.DayOfWeek;
        if (!days.Contains(iso)) return false;
        var hm = local.ToString("HH:mm");
        return string.CompareOrdinal(c.Or("bh_start", "00:00"), hm) <= 0 && string.CompareOrdinal(hm, c.Or("bh_end", "23:59")) < 0;
    }

    public static bool MayDispatch(IReadOnlyDictionary<string, string?> c) =>
        !ClaimMode(c) && c.Get("routing_enabled") == "1" && (InBusinessHours(c) || c.Get("bh_offhours_route") == "1");

    public static List<string> Categories(IReadOnlyDictionary<string, string?> c) =>
        (c.Get("ticket_categories") ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
}

public static class Labels
{
    public static readonly Dictionary<string, string> Channel = new()
    {
        ["zalo"] = "Zalo", ["messenger"] = "Messenger", ["whatsapp"] = "WhatsApp", ["email"] = "Email",
        ["sms"] = "SMS", ["web"] = "Chat website", ["app"] = "Chat ứng dụng", ["call"] = "Cuộc gọi",
    };
    public static string Of(string? ch) => ch is not null && Channel.TryGetValue(ch, out var v) ? v : ch ?? "";

    public static readonly Dictionary<string, string> Results = new()
    {
        ["resolved"] = "Đã giải quyết", ["follow_up"] = "Cần theo dõi thêm", ["escalated"] = "Chuyển bộ phận khác",
        ["unresolved"] = "Chưa giải quyết", ["auto"] = "Tự đóng (không hoạt động)",
    };

    public static readonly string[] BusyReasons = ["Nghỉ trưa", "Nghỉ giải lao", "Đang họp", "Đào tạo", "Đang gọi điện cho khách",
        "Xử lý công việc khác", "Sự cố kỹ thuật"];
}
