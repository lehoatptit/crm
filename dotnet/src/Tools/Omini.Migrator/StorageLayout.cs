using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Omini.Shared.Data;
using Omini.Shared.Files;

namespace Omini.Migrator;

/// <summary>
/// Chuyển tệp kiểu cũ (uploads/YYYY/MM/&lt;token&gt;) sang cấu trúc theo nguồn & kênh:
/// customer/&lt;kênh&gt;/YYYY/MM/DD · agent/&lt;kênh&gt;/YYYY/MM/DD · facebook/comments|replies/YYYY/MM/DD.
/// Idempotent: chỉ xử lý dòng còn đường dẫn kiểu cũ; tệp không có trên đĩa thì giữ nguyên dòng.
/// </summary>
public static partial class StorageLayout
{
    [GeneratedRegex(@"^\d{4}[/\\]\d{2}[/\\][^/\\]+$")] private static partial Regex OldPath();
    [GeneratedRegex(@"""upload_id""\s*:\s*(\d+)")] private static partial Regex UploadRef();

    public static async Task Run(AppDb db)
    {
        var root = FileStore.UploadDir;
        if (!Directory.Exists(root)) { Console.WriteLine($"[migrator] tệp: chưa có thư mục {root} — bỏ qua sắp xếp"); return; }
        var old = (await db.Uploads.Select(u => new { u.Id, u.Path }).ToListAsync()).Where(u => OldPath().IsMatch(u.Path)).Select(u => u.Id).ToList();
        if (old.Count == 0) { Console.WriteLine("[migrator] tệp: cấu trúc thư mục đã mới nhất"); return; }

        // kênh của từng tệp: theo hội thoại của tệp, hoặc theo tin nhắn đính kèm tệp đó
        var convCh = await db.Conversations.AsNoTracking().Select(c => new { c.Id, c.Channel }).ToDictionaryAsync(c => c.Id, c => c.Channel);
        var byUpload = new Dictionary<int, string>();
        var msgs = await db.Messages.AsNoTracking().Where(m => m.Attachments != null && m.Attachments.Contains("upload_id")).Select(m => new { m.ConversationId, m.Attachments }).ToListAsync();
        foreach (var m in msgs)
            foreach (Match x in UploadRef().Matches(m.Attachments!))
                if (int.TryParse(x.Groups[1].Value, out var uid) && convCh.TryGetValue(m.ConversationId, out var ch)) byUpload.TryAdd(uid, ch);
        var fbUrls = (await db.FbComments.AsNoTracking().Where(c => c.Attachment != null && c.Attachment.StartsWith("/files/")).Select(c => new { c.Attachment, c.IsPage }).ToListAsync())
            .GroupBy(c => c.Attachment!).ToDictionary(g => g.Key, g => g.First().IsPage);

        int moved = 0, missing = 0;
        foreach (var chunk in old.Chunk(500))
        {
            var ups = await db.Uploads.Where(u => chunk.Contains(u.Id)).ToListAsync();
            foreach (var u in ups)
            {
                var rel = FileStore.RelUrl(u);
                string folder;
                if (fbUrls.TryGetValue(rel, out var isPage)) folder = FileStore.Folder(isPage ? "facebook-reply" : "facebook-comment");
                else
                {
                    var ch = (u.ConversationId is int cid ? convCh.GetValueOrDefault(cid) : null) ?? byUpload.GetValueOrDefault(u.Id);
                    folder = FileStore.Folder(u.Source == "customer" ? "customer" : "agent", ch);
                }
                var src = Path.Combine(root, u.Path);
                var dst = FileStore.DatedPath(folder, u.CreatedAt + Clock.Vn, Path.GetFileName(u.Path));
                var full = Path.Combine(root, dst);
                if (!File.Exists(src)) { missing++; continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.Move(src, full, overwrite: false);
                u.Path = dst;
                moved++;
            }
            await db.SaveChangesAsync();
        }
        // dọn thư mục YYYY/MM cũ đã trống
        foreach (var dir in Directory.GetDirectories(root).Where(d => Regex.IsMatch(Path.GetFileName(d), @"^\d{4}$")))
        {
            foreach (var sub in Directory.GetDirectories(dir)) if (!Directory.EnumerateFileSystemEntries(sub).Any()) Directory.Delete(sub);
            if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
        }
        Console.WriteLine($"[migrator] tệp: đã chuyển {moved} tệp sang cấu trúc mới" + (missing > 0 ? $", {missing} tệp không có trên đĩa (giữ nguyên)" : ""));
    }
}
