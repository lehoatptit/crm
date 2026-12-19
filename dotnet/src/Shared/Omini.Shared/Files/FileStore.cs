using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Logging;
using Omini.Shared.Data;

namespace Omini.Shared.Files;

public class FileError(string msg) : Exception(msg);

/// <summary>
/// Lưu ảnh / tệp đính kèm trên volume dùng chung (UPLOAD_DIR, mặc định /data/uploads/&lt;năm&gt;/&lt;tháng&gt;/),
/// phục vụ qua /files/&lt;token&gt;/&lt;tên&gt;. Giống files.py của bản Python.
/// </summary>
public static partial class FileStore
{
    public static int MaxMb => int.TryParse(Environment.GetEnvironmentVariable("UPLOAD_MAX_MB"), out var m) && m > 0 ? m : 25;
    static readonly HashSet<string> Blocked = [".exe", ".msi", ".bat", ".cmd", ".com", ".scr", ".ps1", ".vbs", ".vbe", ".js", ".jse", ".wsf",
        ".jar", ".sh", ".dll", ".cpl", ".hta", ".lnk", ".reg", ".pif", ".msp", ".app", ".dmg"];
    static readonly HashSet<string> TextExt = [".txt", ".csv", ".log", ".json", ".xml", ".md", ".tsv", ".ini", ".yaml", ".yml", ".conf", ".sql"];
    static readonly string[] Inline = ["image/png", "image/jpeg", "image/gif", "image/webp", "image/bmp", "audio/", "video/"];
    static readonly FileExtensionContentTypeProvider Types = new();
    static string _publicBase = "";

    public static string UploadDir => Environment.GetEnvironmentVariable("UPLOAD_DIR") ?? "/data/uploads";

    public static void RememberBase(string url)
    {
        if (!string.IsNullOrEmpty(url) && _publicBase == "") _publicBase = url.TrimEnd('/');
    }

    public static string PublicBase => (Environment.GetEnvironmentVariable("PUBLIC_URL") ?? _publicBase).TrimEnd('/');

    [GeneratedRegex("[\\x00-\\x1f<>:\"/\\\\|?*]+")] private static partial Regex BadChars();

    public static string SafeName(string? name)
    {
        var n = Path.GetFileName((name ?? "").Replace('\\', '/')).Trim();
        if (n == "") n = "tep";
        n = BadChars().Replace(n.Normalize(System.Text.NormalizationForm.FormC), "_");
        return n.Length > 150 ? n[..150] : n;
    }

    public static string KindOf(string name, string mime)
    {
        var ext = Path.GetExtension(name).ToLowerInvariant();
        if (mime.StartsWith("image/") && mime != "image/svg+xml") return "image";
        if (mime.StartsWith("video/")) return "video";
        if (mime.StartsWith("audio/")) return "audio";
        if (TextExt.Contains(ext) || mime.StartsWith("text/")) return "text";
        return "file";
    }

    public static string GuessMime(string name, string? given = null)
    {
        var g = (given ?? "").Split(';')[0].Trim().ToLowerInvariant();
        if (g != "" && g != "application/octet-stream" && g != "binary/octet-stream") return g;
        return Types.TryGetContentType(name, out var t) ? t : "application/octet-stream";
    }

    public static string? ExtFor(string? mime)
    {
        mime = (mime ?? "").Split(';')[0].Trim();
        return Types.Mappings.FirstOrDefault(kv => kv.Value == mime).Key;
    }

    /// <summary>
    /// Thư mục con theo nguồn & kênh (dưới UPLOAD_DIR), rồi tới YYYY/MM/DD:
    ///   customer/&lt;kênh&gt;  — tệp khách gửi (zalo, messenger, whatsapp, email, web, app...)
    ///   agent/&lt;kênh&gt;     — tệp nhân viên gửi trong hội thoại · agent/other — tệp tải lên khác
    ///   facebook/comments — ảnh / sticker / GIF khách bình luận · facebook/replies — ảnh / GIF / video Trang trả lời
    /// </summary>
    public static string Folder(string source, string? channel = null)
    {
        var ch = new string((channel ?? "").ToLowerInvariant().Where(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_').ToArray());
        if (ch.Length is 0 or > 20) ch = "other";
        return source switch
        {
            "customer" => $"customer/{ch}",
            "facebook-comment" => "facebook/comments",
            "facebook-reply" => "facebook/replies",
            "facebook-post" => "facebook/posts",
            _ => $"agent/{ch}",
        };
    }

    public static string DatedPath(string folder, DateTime at, string fileName) => $"{folder}/{at:yyyy}/{at:MM}/{at:dd}/{fileName}";

    public static async Task<Upload> Save(AppDb db, byte[] data, string? name, string? mime = null, string source = "agent",
        int? userId = null, int? conversationId = null, string? folder = null)
    {
        var n = SafeName(name);
        var ext = Path.GetExtension(n).ToLowerInvariant();
        if (Blocked.Contains(ext)) throw new FileError($"Không cho phép gửi tệp chạy được ({ext})");
        if (data.Length == 0) throw new FileError("Tệp rỗng");
        if (data.Length > MaxMb * 1024L * 1024) throw new FileError($"Tệp vượt quá {MaxMb} MB");
        var m = GuessMime(n, mime);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var rel = DatedPath(folder ?? Folder(source), Clock.Now + Clock.Vn, token + ext);
        var full = Path.Combine(UploadDir, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllBytesAsync(full, data);
        var up = new Upload
        {
            Token = token, Name = n, Mime = m, Kind = KindOf(n, m), Size = data.Length, Path = rel,
            Sha256 = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant(), Source = source,
            UploadedBy = userId, ConversationId = conversationId, CreatedAt = Clock.Now,
        };
        db.Uploads.Add(up);
        await db.SaveChangesAsync();
        return up;
    }

    public static string FullPath(Upload up)
    {
        var root = Path.GetFullPath(UploadDir);
        var p = Path.GetFullPath(Path.Combine(root, up.Path));
        if (!p.StartsWith(root.TrimEnd('/') + "/")) throw new FileError("Đường dẫn tệp không hợp lệ");
        return p;
    }

    public static Task<byte[]> Read(Upload up) => File.ReadAllBytesAsync(FullPath(up));

    public static string RelUrl(Upload up) => $"/files/{up.Token}/{Uri.EscapeDataString(up.Name)}";

    public static string Url(Upload up)
    {
        var b = PublicBase;
        if (b == "") throw new FileError("Chưa cấu hình PUBLIC_URL (https://ten-mien) nên nền tảng không tải được tệp");
        return b + RelUrl(up);
    }

    /// <summary>JSON lưu trong messages.attachments.</summary>
    public static Dictionary<string, object?> Att(Upload up) => new()
    {
        ["type"] = up.Kind is "image" or "video" or "audio" ? up.Kind : "file", ["kind"] = up.Kind, ["url"] = RelUrl(up),
        ["name"] = up.Name, ["size"] = up.Size, ["mime"] = up.Mime, ["upload_id"] = up.Id,
    };

    public static bool IsInline(string mime) => Inline.Any(mime.StartsWith);

    [GeneratedRegex("filename\\*?=(?:UTF-8'')?\"?([^\";]+)")] private static partial Regex CdName();

    /// <summary>Tải tệp khách gửi từ nền tảng về máy chủ để không hết hạn (best effort).</summary>
    public static async Task<Upload?> FetchRemote(AppDb db, HttpClient http, ILogger log, string url, string? name = null,
        Dictionary<string, string>? headers = null, int? conversationId = null, string? kindHint = null, string? folder = null)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            foreach (var (k, v) in headers ?? []) req.Headers.TryAddWithoutValidation(k, v);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var r = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            if ((int)r.StatusCode >= 400) throw new FileError($"HTTP {(int)r.StatusCode}");
            var max = MaxMb * 1024L * 1024;
            if (r.Content.Headers.ContentLength > max) throw new FileError("quá lớn");
            await using var s = await r.Content.ReadAsStreamAsync(cts.Token);
            using var ms = new MemoryStream();
            var buf = new byte[81920];
            int n;
            while ((n = await s.ReadAsync(buf, cts.Token)) > 0)
            {
                ms.Write(buf, 0, n);
                if (ms.Length > max) throw new FileError("quá lớn");
            }
            var mime = r.Content.Headers.ContentType?.ToString();
            var cd = r.Content.Headers.ContentDisposition?.ToString() ?? "";
            if (string.IsNullOrEmpty(name))
            {
                var m = CdName().Match(cd);
                name = m.Success ? m.Groups[1].Value : Path.GetFileName(url.Split('?')[0]);
                if (string.IsNullOrEmpty(name)) name = kindHint ?? "tep";
            }
            if (!name.Contains('.')) name += ExtFor(mime) ?? "";
            return await Save(db, ms.ToArray(), name, mime, "customer", conversationId: conversationId, folder: folder);
        }
        catch (Exception e)
        {
            log.LogWarning("không tải được tệp đính kèm của khách: {Err}", e.Message);
            return null;
        }
    }
}
