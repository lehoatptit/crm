using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Omini.Shared.Data;

namespace Omini.Shared.Web;

/// <summary>Lỗi nghiệp vụ trả về {"detail": "..."} với mã HTTP — như HTTPException của FastAPI.</summary>
public class ApiError(int status, string detail = "") : Exception(detail)
{
    public int Status { get; } = status;
    public string Detail { get; } = detail;
    public static ApiError NotFound(string d = "Không tìm thấy") => new(404, d);
    public static ApiError Forbidden(string d = "Không có quyền") => new(403, d);
    public static ApiError Bad(string d) => new(400, d);
}

/// <summary>Mật khẩu PBKDF2-SHA256 200.000 vòng, định dạng "pbkdf2$salt$hex" — tương thích bản Python (người dùng cũ giữ mật khẩu).</summary>
public static class Passwords
{
    public static string Hash(string pw)
    {
        var salt = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        return $"pbkdf2${salt}${Derive(pw, salt)}";
    }

    public static bool Verify(string pw, string stored)
    {
        var parts = (stored ?? "").Split('$');
        if (parts.Length != 3) return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Derive(pw, parts[1])), Encoding.ASCII.GetBytes(parts[2]));
    }

    static string Derive(string pw, string salt) =>
        Convert.ToHexString(Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pw), Encoding.UTF8.GetBytes(salt), 200_000, HashAlgorithmName.SHA256, 32)).ToLowerInvariant();
}

/// <summary>JWT HS256 {sub, exp} — cùng định dạng PyJWT nên token cũ vẫn hợp lệ nếu dùng chung SECRET_KEY.</summary>
public static class Jwt
{
    static byte[]? _key;
    public static int TokenHours => int.TryParse(Environment.GetEnvironmentVariable("TOKEN_HOURS"), out var h) ? h : 12;

    public static string SecretKey
    {
        get
        {
            var k = Environment.GetEnvironmentVariable("SECRET_KEY");
            if (!string.IsNullOrWhiteSpace(k)) return k;
            // môi trường dev: sinh và lưu một khóa ngẫu nhiên (production luôn đặt SECRET_KEY trong .env)
            var dir = Environment.GetEnvironmentVariable("DATA_DIR") ?? "data";
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, ".secret_key");
            if (!File.Exists(path)) File.WriteAllText(path, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant());
            return File.ReadAllText(path).Trim();
        }
    }

    static byte[] Key => _key ??= Encoding.UTF8.GetBytes(SecretKey);

    static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    static byte[] UnB64(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }

    public static string Create(int userId)
    {
        var exp = DateTimeOffset.UtcNow.AddHours(TokenHours).ToUnixTimeSeconds();
        var head = B64(Encoding.UTF8.GetBytes("{\"alg\":\"HS256\",\"typ\":\"JWT\"}"));
        var body = B64(Encoding.UTF8.GetBytes($"{{\"sub\":\"{userId}\",\"exp\":{exp}}}"));
        var sig = B64(HMACSHA256.HashData(Key, Encoding.ASCII.GetBytes(head + "." + body)));
        return $"{head}.{body}.{sig}";
    }

    /// <summary>Trả về user id, hoặc null nếu token sai / hết hạn.</summary>
    public static int? Validate(string? token)
    {
        if (string.IsNullOrEmpty(token)) return null;
        var p = token.Split('.');
        if (p.Length != 3) return null;
        try
        {
            var expected = HMACSHA256.HashData(Key, Encoding.ASCII.GetBytes(p[0] + "." + p[1]));
            if (!CryptographicOperations.FixedTimeEquals(expected, UnB64(p[2]))) return null;
            var head = JsonNode.Parse(UnB64(p[0]))!.AsObject();
            if (head.Str("alg") != "HS256") return null;
            var body = JsonNode.Parse(UnB64(p[1]))!.AsObject();
            if (body["exp"] is { } e && e.GetValue<double>() < DateTimeOffset.UtcNow.ToUnixTimeSeconds()) return null;
            return int.TryParse(body.Str("sub"), out var id) ? id : null;
        }
        catch (Exception e) when (e is FormatException or JsonException or InvalidOperationException) { return null; }
    }
}

public static class AuthExt
{
    public static readonly string[] Leads = ["admin", "manager", "leader"];
    public static bool SeesAll(this User u) => Leads.Contains(u.Role);

    /// <summary>Người dùng hiện tại (Bearer token) — 401 như current_user() của Python.</summary>
    public static async Task<User> CurrentUser(this HttpContext ctx, AppDb db)
    {
        if (ctx.Items["omini.user"] is User cached) return cached;
        var h = ctx.Request.Headers.Authorization.ToString();
        if (!h.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) throw new ApiError(401, "Chưa đăng nhập");
        var uid = Jwt.Validate(h[7..].Trim()) ?? throw new ApiError(401, "Phiên đăng nhập hết hạn");
        var user = await db.Users.FirstOrDefaultAsync(x => x.Id == uid);
        if (user is null || !user.Active) throw new ApiError(401, "Tài khoản không hợp lệ");
        ctx.Items["omini.user"] = user;
        return user;
    }

    public static async Task<User> RequireAdmin(this HttpContext ctx, AppDb db)
    {
        var u = await ctx.CurrentUser(db);
        if (u.Role != "admin") throw new ApiError(403, "Chỉ quản trị viên được phép");
        return u;
    }

    /// <summary>require_lead: quản lý hoặc trưởng nhóm.</summary>
    public static void RequireLead(this User u, string msg = "Chỉ quản lý hoặc trưởng nhóm được phép")
    {
        if (!u.SeesAll()) throw new ApiError(403, msg);
    }

    public static void CheckAccess(this User user, IOwned? obj)
    {
        if (obj is null) throw new ApiError(404, "Không tìm thấy");
        if (!user.SeesAll() && obj.OwnerId is not null && obj.OwnerId != user.Id)
            throw new ApiError(403, "Bạn không có quyền với bản ghi này");
    }

    public static async Task<Dictionary<int, string>> UserNames(this AppDb db) =>
        await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Name);

    public static async Task<Dictionary<int, string>> TeamNames(this AppDb db) =>
        await db.Teams.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Name);

    public static string? Get(this Dictionary<int, string> d, int? id) => id is int i && d.TryGetValue(i, out var v) ? v : null;

    public static bool SafeEquals(string? a, string? b) =>
        a is not null && b is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
