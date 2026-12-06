using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Omini.Shared.Data;
using Omini.Shared.Web;

namespace Omini.Crm;

/// <summary>CRUD chung cho customer / lead / deal / task — tương đương register_crud() của bản Python.</summary>
public static class Crud
{
    public static string Pascal(string snake) =>
        string.Concat(snake.Split('_').Select(w => w.Length == 0 ? w : char.ToUpperInvariant(w[0]) + w[1..]));

    /// <summary>Hiển thị giá trị như str() của Python trong nhật ký thay đổi.</summary>
    public static string Py(object? v) => v switch
    {
        null => "None",
        bool b => b ? "True" : "False",
        double d => d == Math.Floor(d) && Math.Abs(d) < 1e16 ? d.ToString("0", CultureInfo.InvariantCulture) + ".0" : d.ToString("R", CultureInfo.InvariantCulture),
        DateOnly x => x.ToString("yyyy-MM-dd"),
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
    };

    public static void LogActivity(AppDb db, string rtype, int rid, string content, User? user, string kind = "system") =>
        db.Activities.Add(new Activity { Kind = kind, Content = content, RelatedType = rtype, RelatedId = rid, UserId = user?.Id, CreatedAt = Clock.Now });

    public static IQueryable<T> Scoped<T>(IQueryable<T> q, User user) where T : class, IOwned =>
        user.SeesAll() ? q : q.Where(x => x.OwnerId == user.Id || x.OwnerId == null);

    static IQueryable<T> WhereEq<T>(IQueryable<T> q, string prop, object? val)
    {
        var p = Expression.Parameter(typeof(T), "x");
        var m = Expression.Property(p, prop);
        var body = Expression.Equal(m, Expression.Constant(val, m.Type));
        return q.Where(Expression.Lambda<Func<T, bool>>(body, p));
    }

    static readonly MethodInfo ILike = typeof(NpgsqlDbFunctionsExtensions).GetMethod(nameof(NpgsqlDbFunctionsExtensions.ILike),
        [typeof(DbFunctions), typeof(string), typeof(string)])!;

    static IQueryable<T> Search<T>(IQueryable<T> q, string[] cols, string like)
    {
        var p = Expression.Parameter(typeof(T), "x");
        Expression? any = null;
        foreach (var c in cols)
        {
            var call = Expression.Call(ILike, Expression.Constant(EF.Functions), Expression.Property(p, Pascal(c)), Expression.Constant(like));
            any = any is null ? call : Expression.OrElse(any, call);
        }
        return q.Where(Expression.Lambda<Func<T, bool>>(any!, p));
    }

    static T Parse<T>(JsonObject o) where T : IInput
    {
        T v;
        try { v = o.Deserialize<T>(J.Opts)!; }
        catch (JsonException e) { throw new ApiError(422, $"{e.Path?.TrimStart('$', '.') ?? "body"}: Input should be a valid value"); }
        v.Check();
        return v;
    }

    public static void Register<T, TIn>(RouteGroupBuilder api, string name, Func<AppDb, DbSet<T>> set, string[] searchCols, string[] filterCols)
        where T : class, IOwned, new() where TIn : class, IInput
    {
        var path = $"/{name}s";
        var inProps = typeof(TIn).GetProperties();
        var entProps = inProps.ToDictionary(p => p.Name, p => typeof(T).GetProperty(p.Name)!);
        var fieldNames = inProps.Select(p => J.Opts.PropertyNamingPolicy!.ConvertName(p.Name)).ToHashSet();
        var logged = name is "customer" or "lead" or "deal";

        api.MapGet(path, async (HttpContext ctx, AppDb db, string? q, int? page, int? size) =>
        {
            var user = await ctx.CurrentUser(db);
            var stmt = Scoped(set(db).AsNoTracking(), user);
            if (!string.IsNullOrEmpty(q)) stmt = Search(stmt, searchCols, $"%{q}%");
            foreach (var col in filterCols.Append("owner_id"))
            {
                var val = ctx.Request.Query[col].ToString();
                if (string.IsNullOrEmpty(val)) continue;
                var prop = typeof(T).GetProperty(Pascal(col))!;
                object? typed = col == "done" ? val is "1" or "true"
                    : col.EndsWith("_id") ? (int.TryParse(val, out var i) ? i : throw new ApiError(422, $"{col}: Input should be a valid integer"))
                    : val;
                if (prop.PropertyType == typeof(int?) && typed is int n) typed = (int?)n;
                stmt = WhereEq(stmt, prop.Name, typed);
            }
            var total = await stmt.CountAsync();
            var pg = page ?? 1;
            var sz = Math.Max(1, Math.Min(size ?? 50, 1000));
            var rows = await stmt.OrderByDescending(x => x.Id).Skip((Math.Max(pg, 1) - 1) * sz).Take(sz).ToListAsync();
            var names = await db.UserNames();
            var items = rows.Select(r => { var d = J.Obj(r); d["owner_name"] = names.Get(r.OwnerId); return d; }).ToList();
            if (name == "deal")
            {
                var ids = rows.Cast<Deal>().Where(d => d.CustomerId != null).Select(d => d.CustomerId!.Value).Distinct().ToList();
                var cust = await db.Customers.Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name);
                foreach (var (d, r) in items.Zip(rows.Cast<Deal>())) d["customer_name"] = cust.Get(r.CustomerId);
            }
            return Results.Json(new { items, total, page = pg, size = sz }, J.Opts);
        });

        api.MapGet(path + "/{id:int}", async (int id, HttpContext ctx, AppDb db) =>
        {
            var user = await ctx.CurrentUser(db);
            var obj = await set(db).FindAsync(id);
            user.CheckAccess(obj);
            var d = J.Obj(obj);
            var names = await db.UserNames();
            d["owner_name"] = names.Get(obj!.OwnerId);
            if (logged)
            {
                var acts = await db.Activities.Where(a => a.RelatedType == name && a.RelatedId == id).OrderByDescending(a => a.Id).Take(200).ToListAsync();
                d["activities"] = new JsonArray(acts.Select(a => (JsonNode)J.Merge(a, new { user_name = names.Get(a.UserId) })).ToArray());
                var tasks = await db.Tasks.Where(t => t.RelatedType == name && t.RelatedId == id).OrderBy(t => t.Done).ThenBy(t => t.DueDate).ToListAsync();
                d["tasks"] = new JsonArray(tasks.Select(t => (JsonNode)J.Obj(t)).ToArray());
            }
            if (name is "customer" or "lead")
            {
                var convs = name == "customer" ? db.Conversations.Where(c => c.CustomerId == id) : db.Conversations.Where(c => c.LeadId == id);
                d["conversations"] = J.Node(await convs.Select(c => new { id = c.Id, channel = c.Channel, name = c.Name, last_text = c.LastText }).ToListAsync());
            }
            if (name == "customer")
                d["deals"] = new JsonArray((await db.Deals.Where(x => x.CustomerId == id).ToListAsync()).Select(x => (JsonNode)J.Obj(x)).ToArray());
            if (obj is Deal { CustomerId: int cid })
                d["customer_name"] = (await db.Customers.FindAsync(cid))?.Name;
            return d;
        });

        api.MapPost(path, async (JsonObject body, HttpContext ctx, AppDb db) =>
        {
            var user = await ctx.CurrentUser(db);
            var data = Parse<TIn>(body);
            var obj = new T();
            foreach (var p in inProps) entProps[p.Name].SetValue(obj, p.GetValue(data));
            var own = user.SeesAll() ? obj.OwnerId : null;
            obj.OwnerId = own is int o && o != 0 ? o : user.Id;
            set(db).Add(obj);
            await db.SaveChangesAsync();
            if (logged)
            {
                LogActivity(db, name, obj.Id, $"{user.Name} đã tạo bản ghi", user);
                await db.SaveChangesAsync();
            }
            return J.Obj(obj);
        });

        api.MapPatch(path + "/{id:int}", async (int id, JsonObject patch, HttpContext ctx, AppDb db) =>
        {
            var user = await ctx.CurrentUser(db);
            var obj = await set(db).FindAsync(id);
            user.CheckAccess(obj);
            var merged = new JsonObject();
            foreach (var (k, v) in J.Obj(obj)) if (fieldNames.Contains(k)) merged[k] = v?.DeepClone();
            foreach (var (k, v) in patch) merged[k] = v?.DeepClone();
            var data = Parse<TIn>(merged);
            if (!user.SeesAll()) typeof(TIn).GetProperty("OwnerId")!.SetValue(data, obj!.OwnerId ?? user.Id);
            var changes = new List<string>();
            var changed = false;
            foreach (var p in inProps)
            {
                var ep = entProps[p.Name];
                var (old, nw) = (ep.GetValue(obj), p.GetValue(data));
                if (Equals(old, nw)) continue;
                var col = J.Opts.PropertyNamingPolicy!.ConvertName(p.Name);
                if (col is "status" or "stage" or "value" or "owner_id") changes.Add($"{col}: {Py(old)} → {Py(nw)}");
                ep.SetValue(obj, nw);
                changed = true;
            }
            if (obj is Deal deal && changed) deal.UpdatedAt = Clock.Now;
            if (changes.Count > 0 && logged) LogActivity(db, name, obj!.Id, $"{user.Name} cập nhật " + string.Join(", ", changes), user);
            await db.SaveChangesAsync();
            return J.Obj(obj);
        });

        api.MapDelete(path + "/{id:int}", async (int id, HttpContext ctx, AppDb db) =>
        {
            var user = await ctx.CurrentUser(db);
            var obj = await set(db).FindAsync(id);
            user.CheckAccess(obj);
            if (logged) await db.Activities.Where(a => a.RelatedType == name && a.RelatedId == id).ExecuteDeleteAsync();
            set(db).Remove(obj!);
            await db.SaveChangesAsync();
            return new { ok = true };
        });
    }
}
