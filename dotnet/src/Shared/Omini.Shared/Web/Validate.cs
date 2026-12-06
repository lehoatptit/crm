using System.Text.RegularExpressions;

namespace Omini.Shared.Web;

/// <summary>Kiểm tra dữ liệu vào giống Pydantic Field(...) — lỗi 422 "trường: lý do".</summary>
public static class V
{
    static ApiError E(string field, string msg) => new(422, $"{field}: {msg}");

    public static string Req(string? v, string field, int min = 1, int max = int.MaxValue)
    {
        if (v is null) throw E(field, "Field required");
        if (v.Length < min) throw E(field, $"String should have at least {min} character{(min > 1 ? "s" : "")}");
        if (v.Length > max) throw E(field, $"String should have at most {max} characters");
        return v;
    }

    public static string? Opt(string? v, string field, int max)
    {
        if (v is not null && v.Length > max) throw E(field, $"String should have at most {max} characters");
        return v;
    }

    public static string? Pattern(string? v, string field, string pattern)
    {
        if (v is not null && !Regex.IsMatch(v, pattern)) throw E(field, $"String should match pattern '{pattern}'");
        return v;
    }

    public static string OneOf(string? v, string field, params string[] allowed)
    {
        if (v is null || !allowed.Contains(v)) throw E(field, $"String should match pattern '^({string.Join("|", allowed)})$'");
        return v;
    }

    public static int Range(int v, string field, int min, int max)
    {
        if (v < min) throw E(field, $"Input should be greater than or equal to {min}");
        if (v > max) throw E(field, $"Input should be less than or equal to {max}");
        return v;
    }

    public static int? Range(int? v, string field, int min, int max) => v is int i ? Range(i, field, min, max) : null;

    public static T Body<T>(T? v) where T : class => v ?? throw new ApiError(422, "body: Field required");
}
