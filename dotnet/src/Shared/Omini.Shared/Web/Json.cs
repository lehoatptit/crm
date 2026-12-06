using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Omini.Shared.Web;

/// <summary>JSON giống hệt bản Python/FastAPI: snake_case, thời gian "2026-12-06T10:00:00.123456" (UTC, không 'Z').</summary>
public static class J
{
    public static readonly JsonSerializerOptions Opts = Configure(new JsonSerializerOptions(JsonSerializerDefaults.Web));

    public static JsonSerializerOptions Configure(JsonSerializerOptions o)
    {
        o.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
        o.DictionaryKeyPolicy = null;
        o.PropertyNameCaseInsensitive = true;
        o.NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals;
        o.Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
        o.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
        foreach (var c in new JsonConverter[] { new DateTimeConv(), new NullableIntConv(), new NullableDateOnlyConv(), new LenientBoolConv(), new LenientNullableBoolConv() })
            if (!o.Converters.Any(x => x.GetType() == c.GetType())) o.Converters.Add(c);
        return o;
    }

    /// <summary>Đối tượng → JsonObject (để thêm trường như {**to_dict(x), "owner_name": ...}).</summary>
    public static JsonObject Obj(object? value) =>
        value is null ? new JsonObject() : (JsonSerializer.SerializeToNode(value, value.GetType(), Opts) as JsonObject ?? new JsonObject());

    /// <summary>Gộp thực thể với các trường bổ sung (đối tượng ẩn danh / Dictionary).</summary>
    public static JsonObject Merge(object? entity, object? extra)
    {
        var d = Obj(entity);
        if (extra is null) return d;
        foreach (var (k, v) in Obj(extra)) d[k] = v?.DeepClone();
        return d;
    }

    public static JsonNode? Node(object? v) => v is null ? null : JsonSerializer.SerializeToNode(v, v.GetType(), Opts);

    public static string Dumps(object? v) => JsonSerializer.Serialize(v, Opts);

    public static string Iso(DateTime d) =>
        d.ToString(d.Ticks % TimeSpan.TicksPerSecond == 0 ? "yyyy-MM-ddTHH:mm:ss" : "yyyy-MM-ddTHH:mm:ss.ffffff", CultureInfo.InvariantCulture);

    // ---- đọc giá trị từ JsonObject (body dạng dict như `patch: dict` của Python)
    public static bool Has(this JsonObject o, string k) => o.ContainsKey(k);
    public static string? Str(this JsonObject o, string k)
    {
        if (!o.TryGetPropertyValue(k, out var n) || n is null) return null;
        return n.GetValueKind() == JsonValueKind.String ? n.GetValue<string>() : n.ToJsonString();
    }
    public static int? Int(this JsonObject o, string k)
    {
        if (!o.TryGetPropertyValue(k, out var n) || n is null) return null;
        return n.GetValueKind() switch
        {
            JsonValueKind.Number => (int)n.GetValue<double>(),
            JsonValueKind.String => int.TryParse(n.GetValue<string>(), out var i) ? i : null,
            JsonValueKind.True => 1,
            JsonValueKind.False => 0,
            _ => null,
        };
    }
    /// <summary>Giá trị "truthy" theo kiểu Python (0, "", null, false = sai).</summary>
    public static bool Truthy(this JsonObject o, string k)
    {
        if (!o.TryGetPropertyValue(k, out var n) || n is null) return false;
        return n.GetValueKind() switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => n.GetValue<double>() != 0,
            JsonValueKind.String => n.GetValue<string>().Length > 0,
            JsonValueKind.Array => n.AsArray().Count > 0,
            JsonValueKind.Object => n.AsObject().Count > 0,
            _ => false,
        };
    }
    public static bool? Bool(this JsonObject o, string k)
    {
        if (!o.TryGetPropertyValue(k, out var n) || n is null) return null;
        return o.Truthy(k);
    }
}

public sealed class DateTimeConv : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
    {
        var s = r.GetString() ?? "";
        if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d))
            return DateTime.SpecifyKind(d, DateTimeKind.Unspecified);
        throw new JsonException("Thời gian không hợp lệ");
    }
    public override void Write(Utf8JsonWriter w, DateTime v, JsonSerializerOptions o) => w.WriteStringValue(J.Iso(v));
}

/// <summary>"" → null, "12" → 12 (Pydantic chấp nhận chuỗi số).</summary>
public sealed class NullableIntConv : JsonConverter<int?>
{
    public override int? Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
    {
        switch (r.TokenType)
        {
            case JsonTokenType.Null: return null;
            case JsonTokenType.Number: return r.TryGetInt32(out var i) ? i : (int)r.GetDouble();
            case JsonTokenType.String:
                var s = r.GetString();
                if (string.IsNullOrWhiteSpace(s)) return null;
                if (int.TryParse(s, out var v)) return v;
                throw new JsonException("Giá trị phải là số nguyên");
            default: throw new JsonException("Giá trị phải là số nguyên");
        }
    }
    public override void Write(Utf8JsonWriter w, int? v, JsonSerializerOptions o)
    {
        if (v is null) w.WriteNullValue(); else w.WriteNumberValue(v.Value);
    }
}

public sealed class NullableDateOnlyConv : JsonConverter<DateOnly?>
{
    public override DateOnly? Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
    {
        if (r.TokenType == JsonTokenType.Null) return null;
        var s = r.GetString();
        if (string.IsNullOrWhiteSpace(s)) return null;
        if (DateOnly.TryParse(s.Length > 10 ? s[..10] : s, CultureInfo.InvariantCulture, out var d)) return d;
        throw new JsonException("Ngày không hợp lệ");
    }
    public override void Write(Utf8JsonWriter w, DateOnly? v, JsonSerializerOptions o)
    {
        if (v is null) w.WriteNullValue(); else w.WriteStringValue(v.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
    }
}

public sealed class LenientBoolConv : JsonConverter<bool>
{
    public override bool Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) => r.TokenType switch
    {
        JsonTokenType.True => true,
        JsonTokenType.False => false,
        JsonTokenType.Number => r.GetDouble() != 0,
        JsonTokenType.String => r.GetString()?.ToLowerInvariant() is "1" or "true" or "yes" or "on",
        JsonTokenType.Null => false,
        _ => throw new JsonException("Giá trị phải là true/false"),
    };
    public override void Write(Utf8JsonWriter w, bool v, JsonSerializerOptions o) => w.WriteBooleanValue(v);
}

public sealed class LenientNullableBoolConv : JsonConverter<bool?>
{
    public override bool? Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) =>
        r.TokenType == JsonTokenType.Null ? null : new LenientBoolConv().Read(ref r, typeof(bool), o);
    public override void Write(Utf8JsonWriter w, bool? v, JsonSerializerOptions o)
    {
        if (v is null) w.WriteNullValue(); else w.WriteBooleanValue(v.Value);
    }
}
