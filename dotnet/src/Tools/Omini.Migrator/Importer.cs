using System.Data.Common;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using Omini.Shared.Data;
using Omini.Shared.Web;

namespace Omini.Migrator;

/// <summary>
/// Chép dữ liệu từ CSDL của bản Python (SQLite hoặc PostgreSQL, schema public) sang các schema mới.
/// Tên bảng / cột giữ nguyên nên chép 1-1; id giữ nguyên, sau đó đặt lại sequence.
/// </summary>
public static class Importer
{
    public static async Task Run(AppDb db, string targetCs, string from, bool force)
    {
        await using var target = new NpgsqlConnection(targetCs);
        await target.OpenAsync();
        if (!force)
            foreach (var (_, schema, table) in AppDb.Map)
            {
                if (table == "settings") continue;
                await using var chk = new NpgsqlCommand($"SELECT EXISTS (SELECT 1 FROM \"{schema}\".\"{table}\")", target);
                if ((bool)(await chk.ExecuteScalarAsync())!)
                {
                    Console.WriteLine($"[import] BỎ QUA: bảng {schema}.{table} đã có dữ liệu (đặt IMPORT_FORCE=1 để xóa và nhập lại)");
                    return;
                }
            }

        await using DbConnection src = from.StartsWith("sqlite:", StringComparison.OrdinalIgnoreCase)
            ? new SqliteConnection($"Data Source={from[(from.IndexOf(":///", StringComparison.Ordinal) is var k and >= 0 ? k + 4 : 7)..]};Mode=ReadOnly")
            : new NpgsqlConnection(ToNpgsql(from));
        await src.OpenAsync();
        Console.WriteLine($"[import] nguồn: {(src is SqliteConnection ? "SQLite" : "PostgreSQL")}");

        await using var tx = await target.BeginTransactionAsync();
        foreach (var (_, schema, table) in AppDb.Map)
        {
            var srcCols = await SourceColumns(src, table);
            if (srcCols.Count == 0) { Console.WriteLine($"[import] {table}: không có ở nguồn — bỏ qua"); continue; }
            var tgtCols = await TargetColumns(target, schema, table);
            var cols = srcCols.Where(tgtCols.ContainsKey).ToList();
            await using (var del = new NpgsqlCommand($"DELETE FROM \"{schema}\".\"{table}\"", target, tx)) await del.ExecuteNonQueryAsync();

            await using var read = src.CreateCommand();
            read.CommandText = $"SELECT {string.Join(", ", cols.Select(c => $"\"{c}\""))} FROM \"{table}\"";
            await using var rd = await read.ExecuteReaderAsync();
            var n = 0;
            await using (var w = await target.BeginBinaryImportAsync(
                             $"COPY \"{schema}\".\"{table}\" ({string.Join(", ", cols.Select(c => $"\"{c}\""))}) FROM STDIN (FORMAT BINARY)"))
            {
                while (await rd.ReadAsync())
                {
                    await w.StartRowAsync();
                    for (var i = 0; i < cols.Count; i++)
                    {
                        var v = Convert(rd.IsDBNull(i) ? null : rd.GetValue(i), tgtCols[cols[i]], table, cols[i]);
                        if (v is null) await w.WriteNullAsync();
                        else await w.WriteAsync(v, tgtCols[cols[i]]);
                    }
                    n++;
                }
                await w.CompleteAsync();
            }
            if (tgtCols.ContainsKey("id") && table != "settings")
            {
                await using var seq = new NpgsqlCommand(
                    $"SELECT setval(pg_get_serial_sequence('\"{schema}\".\"{table}\"', 'id'), COALESCE((SELECT MAX(id) FROM \"{schema}\".\"{table}\"), 1), " +
                    $"(SELECT MAX(id) FROM \"{schema}\".\"{table}\") IS NOT NULL)", target, tx);
                await seq.ExecuteScalarAsync();
            }
            Console.WriteLine($"[import] {schema}.{table}: {n} dòng");
        }
        await tx.CommitAsync();
        Console.WriteLine("[import] hoàn tất");
    }

    static string ToNpgsql(string url)
    {
        if (!url.Contains("://")) return url;
        var u = new Uri(url.Replace("postgresql+psycopg2://", "postgresql://").Replace("postgresql+psycopg://", "postgresql://"));
        var ui = u.UserInfo.Split(':', 2);
        return new NpgsqlConnectionStringBuilder
        {
            Host = u.Host, Port = u.Port > 0 ? u.Port : 5432, Database = u.AbsolutePath.Trim('/'),
            Username = Uri.UnescapeDataString(ui[0]), Password = ui.Length > 1 ? Uri.UnescapeDataString(ui[1]) : null,
        }.ConnectionString;
    }

    static async Task<List<string>> SourceColumns(DbConnection src, string table)
    {
        var cols = new List<string>();
        await using var cmd = src.CreateCommand();
        if (src is SqliteConnection)
        {
            cmd.CommandText = $"PRAGMA table_info(\"{table}\")";
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) cols.Add(r.GetString(1));
        }
        else
        {
            cmd.CommandText = "SELECT column_name FROM information_schema.columns WHERE table_schema = 'public' AND table_name = @t ORDER BY ordinal_position";
            var p = cmd.CreateParameter(); p.ParameterName = "t"; p.Value = table; cmd.Parameters.Add(p);
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) cols.Add(r.GetString(0));
        }
        return cols;
    }

    static async Task<Dictionary<string, NpgsqlDbType>> TargetColumns(NpgsqlConnection c, string schema, string table)
    {
        var d = new Dictionary<string, NpgsqlDbType>();
        await using var cmd = new NpgsqlCommand("SELECT column_name, data_type FROM information_schema.columns WHERE table_schema = @s AND table_name = @t", c);
        cmd.Parameters.AddWithValue("s", schema);
        cmd.Parameters.AddWithValue("t", table);
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
            d[r.GetString(0)] = r.GetString(1) switch
            {
                "integer" => NpgsqlDbType.Integer,
                "bigint" => NpgsqlDbType.Bigint,
                "boolean" => NpgsqlDbType.Boolean,
                "double precision" => NpgsqlDbType.Double,
                "date" => NpgsqlDbType.Date,
                "timestamp without time zone" => NpgsqlDbType.Timestamp,
                "timestamp with time zone" => NpgsqlDbType.TimestampTz,
                _ => NpgsqlDbType.Text,
            };
        return d;
    }

    static readonly string[] DtFormats = ["yyyy-MM-dd HH:mm:ss.FFFFFFF", "yyyy-MM-ddTHH:mm:ss.FFFFFFF", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd"];

    static object? Convert(object? v, NpgsqlDbType t, string table, string col)
    {
        if (v is null) return null;
        try
        {
            return t switch
            {
                NpgsqlDbType.Integer => System.Convert.ToInt32(v, CultureInfo.InvariantCulture),
                NpgsqlDbType.Bigint => System.Convert.ToInt64(v, CultureInfo.InvariantCulture),
                NpgsqlDbType.Double => System.Convert.ToDouble(v, CultureInfo.InvariantCulture),
                NpgsqlDbType.Boolean => v switch { bool b => b, string s => s is "1" or "true" or "t" or "True", _ => System.Convert.ToInt64(v) != 0 },
                NpgsqlDbType.Date => v switch
                {
                    DateOnly d => d,
                    DateTime d => DateOnly.FromDateTime(d),
                    _ => DateOnly.Parse(v.ToString()![..10], CultureInfo.InvariantCulture),
                },
                NpgsqlDbType.Timestamp => DateTime.SpecifyKind(v switch
                {
                    DateTime d => d,
                    DateTimeOffset o => o.UtcDateTime,
                    _ => DateTime.ParseExact(v.ToString()!.Trim(), DtFormats, CultureInfo.InvariantCulture, DateTimeStyles.None),
                }, DateTimeKind.Unspecified),
                _ => v is byte[] bytes ? System.Text.Encoding.UTF8.GetString(bytes) : System.Convert.ToString(v, CultureInfo.InvariantCulture),
            };
        }
        catch (Exception e)
        {
            throw new InvalidOperationException($"Không chuyển được {table}.{col} = '{v}' sang {t}: {e.Message}", e);
        }
    }
}
