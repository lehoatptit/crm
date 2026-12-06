using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Omini.Shared.Data;
using Omini.Shared.Web;

namespace Omini.Migrator;

/// <summary>Tạo AppDb với migrations nằm trong project này (dùng cho cả `dotnet ef` lẫn lúc chạy).</summary>
public sealed class DesignFactory : IDesignTimeDbContextFactory<AppDb>
{
    public AppDb CreateDbContext(string[] args) => Create(ServiceDefaults.ConnectionString());

    public static AppDb Create(string cs) => new(new DbContextOptionsBuilder<AppDb>()
        .UseNpgsql(cs, n => n.MigrationsAssembly(typeof(DesignFactory).Assembly.GetName().Name)
            .MigrationsHistoryTable("__ef_migrations", "system").CommandTimeout(600))
        .Options);
}
