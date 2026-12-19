// Công cụ CSDL (chạy một lần mỗi lần triển khai, trước các service):
//   1) tạo/nâng cấp schema + bảng (EF Core migrations) — idempotent
//   2) (tùy chọn) nhập dữ liệu từ bản Python cũ: IMPORT_FROM=sqlite:///duong/dan/crm.db  hoặc  postgresql://user:pass@host/db
//   3) chuẩn hóa dữ liệu cũ, tạo tài khoản admin đầu tiên nếu chưa có người dùng
using Microsoft.EntityFrameworkCore;
using Omini.Migrator;
using Omini.Shared.Data;
using Omini.Shared.Web;

var cs = ServiceDefaults.ConnectionString();
Console.WriteLine($"[migrator] CSDL: {new Npgsql.NpgsqlConnectionStringBuilder(cs) { Password = null }.ConnectionString}");

// Đợi PostgreSQL sẵn sàng (container khởi động cùng lúc)
for (var i = 0; ; i++)
{
    try
    {
        await using var c = new Npgsql.NpgsqlConnection(cs);
        await c.OpenAsync();
        break;
    }
    catch (Exception e) when (i < 30)
    {
        Console.WriteLine($"[migrator] chờ PostgreSQL... ({e.Message})");
        await Task.Delay(2000);
    }
}

await using var db = DesignFactory.Create(cs);
var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
Console.WriteLine(pending.Count > 0 ? $"[migrator] áp dụng migrations: {string.Join(", ", pending)}" : "[migrator] schema đã mới nhất");
await db.Database.MigrateAsync();

var from = Environment.GetEnvironmentVariable("IMPORT_FROM");
if (!string.IsNullOrWhiteSpace(from))
    await Importer.Run(db, cs, from, Environment.GetEnvironmentVariable("IMPORT_FORCE") == "1");

// tệp đính kèm: sắp xếp theo nguồn / kênh / ngày (uploads/customer|agent|facebook/...)
try { await StorageLayout.Run(db); }
catch (Exception e) { Console.WriteLine($"[migrator] tệp: lỗi khi sắp xếp thư mục — {e.Message} (dữ liệu không đổi, sẽ thử lại lần sau)"); }

// "away" (Tạm vắng) đã gộp thành "busy" (Bận)
await db.Users.Where(u => u.Presence == "away").ExecuteUpdateAsync(s => s.SetProperty(u => u.Presence, "busy"));

if (!await db.Users.AnyAsync())
{
    var email = (Environment.GetEnvironmentVariable("ADMIN_EMAIL") ?? "admin@example.com").Trim().ToLowerInvariant();
    var pw = Environment.GetEnvironmentVariable("ADMIN_PASSWORD") ?? "admin123";
    db.Users.Add(new User { Email = email, Name = "Quản trị viên", Role = "admin", PasswordHash = Passwords.Hash(pw), CreatedAt = Clock.Now });
    await db.SaveChangesAsync();
    Console.WriteLine($"[migrator] Đã tạo tài khoản admin {email} — hãy đổi mật khẩu ngay sau khi đăng nhập");
}
Console.WriteLine("[migrator] xong");
