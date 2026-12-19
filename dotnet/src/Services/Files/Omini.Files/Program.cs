// file-service: nhận tệp tải lên và phục vụ tệp đính kèm (schema files, thư mục UPLOAD_DIR).
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using Omini.Shared.Data;
using Omini.Shared.Files;
using Omini.Shared.Web;

var builder = WebApplication.CreateBuilder(args);
builder.AddOmini("files");
var app = builder.Build();
app.UseOmini();

app.MapPost("/api/uploads", async (HttpContext ctx, AppDb db) =>
{
    var user = await ctx.CurrentUser(db);
    FileStore.RememberBase($"{ctx.Request.Scheme}://{ctx.Request.Host}{ctx.Request.PathBase}/");
    if (!ctx.Request.HasFormContentType) throw new ApiError(422, "file: Field required");
    var form = await ctx.Request.ReadFormAsync();
    var file = form.Files["file"] ?? throw new ApiError(422, "file: Field required");
    var limit = FileStore.MaxMb * 1024L * 1024 + 1;
    using var ms = new MemoryStream();
    await using (var s = file.OpenReadStream())
    {
        var buf = new byte[81920];
        int n;
        while (ms.Length < limit && (n = await s.ReadAsync(buf.AsMemory(0, (int)Math.Min(buf.Length, limit - ms.Length)))) > 0)
            ms.Write(buf, 0, n);
    }
    try
    {
        // ?scope=facebook (trả lời bình luận) · ?channel=zalo (gửi trong hội thoại kênh đó)
        var q = ctx.Request.Query;
        var folder = q["scope"] == "facebook" ? FileStore.Folder("facebook-reply") : q["scope"] == "facebook-post" ? FileStore.Folder("facebook-post") : FileStore.Folder("agent", q["channel"].ToString());
        var up = await FileStore.Save(db, ms.ToArray(), file.FileName, file.ContentType, userId: user.Id, folder: folder);
        var d = new Dictionary<string, object?> { ["id"] = up.Id };
        foreach (var (k, v) in FileStore.Att(up)) d[k] = v;
        return Results.Json(d, J.Opts);
    }
    catch (FileError e) { throw ApiError.Bad(e.Message); }
});

app.MapGet("/files/{token}/{name}", async (string token, string name, HttpContext ctx, AppDb db) =>
{
    var up = await db.Uploads.AsNoTracking().FirstOrDefaultAsync(u => u.Token == token) ?? throw ApiError.NotFound("Không tìm thấy tệp");
    string path;
    try { path = FileStore.FullPath(up); }
    catch (FileError) { throw ApiError.NotFound("Không tìm thấy tệp"); }
    if (!File.Exists(path)) throw ApiError.NotFound("Tệp đã bị xóa");
    var inline = FileStore.IsInline(up.Mime);
    var cd = new ContentDispositionHeaderValue(inline ? "inline" : "attachment");
    cd.SetHttpFileName(up.Name);
    var h = ctx.Response.Headers;
    h.ContentDisposition = cd.ToString();
    h.XContentTypeOptions = "nosniff";
    h.ContentSecurityPolicy = "sandbox";
    h.CacheControl = "private, max-age=86400";
    return Results.File(path, inline || up.Kind == "text" ? up.Mime : "application/octet-stream", enableRangeProcessing: true);
});

app.Run();
