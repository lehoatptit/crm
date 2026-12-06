// crm-service: khách hàng, khách tiềm năng, cơ hội, công việc, hoạt động, dashboard, CSV, form web, AI (schema crm).
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Omini.Crm;
using Omini.Shared.Ai;
using Omini.Shared.Data;
using Omini.Shared.Web;

var builder = WebApplication.CreateBuilder(args);
builder.AddOmini("crm");
builder.Services.AddScoped<AiClient>();
var app = builder.Build();
app.UseOmini();
var api = app.MapGroup("/api");

Crud.Register<Customer, CustomerIn>(api, "customer", db => db.Customers, ["name", "phone", "email", "company", "tags"], ["kind", "source"]);
Crud.Register<Lead, LeadIn>(api, "lead", db => db.Leads, ["name", "phone", "email", "company", "need"], ["status", "source"]);
Crud.Register<Deal, DealIn>(api, "deal", db => db.Deals, ["title", "note"], ["stage", "customer_id"]);
Crud.Register<TaskItem, TaskIn>(api, "task", db => db.Tasks, ["title"], ["done", "priority", "related_type", "related_id"]);

static async Task<IOwned?> Get(AppDb db, string rtype, int id) => rtype switch
{
    "customer" => await db.Customers.FindAsync(id),
    "lead" => await db.Leads.FindAsync(id),
    "deal" => await db.Deals.FindAsync(id),
    "task" => await db.Tasks.FindAsync(id),
    _ => throw ApiError.NotFound("Not Found"),
};

// ---------------------------------------------------------------- activities
api.MapPost("/activities", async (ActivityIn data, HttpContext ctx, AppDb db) =>
{
    var user = await ctx.CurrentUser(db);
    data.Check();
    user.CheckAccess(await Get(db, data.RelatedType!, data.RelatedId!.Value));
    var a = new Activity { Kind = data.Kind ?? "note", Content = data.Content!, RelatedType = data.RelatedType!, RelatedId = data.RelatedId.Value, UserId = user.Id, CreatedAt = Clock.Now };
    db.Activities.Add(a);
    await db.SaveChangesAsync();
    return J.Merge(a, new { user_name = user.Name });
});

// ---------------------------------------------------------------- lead convert
static bool QBool(string? v, bool dflt) => string.IsNullOrEmpty(v) ? dflt
    : v.ToLowerInvariant() switch
    {
        "1" or "true" or "t" or "yes" or "y" or "on" => true,
        "0" or "false" or "f" or "no" or "n" or "off" => false,
        _ => throw new ApiError(422, "create_deal: Input should be a valid boolean"),
    };

api.MapPost("/leads/{leadId:int}/convert", async (int leadId, HttpContext ctx, AppDb db) =>
{
    var user = await ctx.CurrentUser(db);
    var createDeal = QBool(ctx.Request.Query["create_deal"], true);
    var dv = ctx.Request.Query["deal_value"].ToString();
    double dealValue = 0;
    if (dv != "" && !double.TryParse(dv, NumberStyles.Float, CultureInfo.InvariantCulture, out dealValue))
        throw new ApiError(422, "deal_value: Input should be a valid number");
    var lead = await db.Leads.FindAsync(leadId);
    user.CheckAccess(lead);
    if (lead!.Status == "converted") throw ApiError.Bad("Lead đã được chuyển đổi");
    await using var tx = await db.Database.BeginTransactionAsync();
    var cust = new Customer
    {
        Name = lead.Name, Phone = lead.Phone, Email = lead.Email, Company = lead.Company, Source = lead.Source, Note = lead.Need,
        OwnerId = lead.OwnerId ?? user.Id, Kind = !string.IsNullOrEmpty(lead.Company) && lead.Company == lead.Name ? "company" : "person", CreatedAt = Clock.Now,
    };
    db.Customers.Add(cust);
    await db.SaveChangesAsync();
    Deal? deal = null;
    if (createDeal)
    {
        deal = new Deal { Title = $"Cơ hội - {lead.Name}", CustomerId = cust.Id, Value = dealValue, OwnerId = cust.OwnerId, Note = lead.Need, CreatedAt = Clock.Now, UpdatedAt = Clock.Now };
        db.Deals.Add(deal);
        await db.SaveChangesAsync();
        Crud.LogActivity(db, "deal", deal.Id, $"Tạo từ khách tiềm năng #{lead.Id}", user);
    }
    lead.Status = "converted";
    await db.Conversations.Where(c => c.LeadId == lead.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.CustomerId, cust.Id));
    Crud.LogActivity(db, "lead", lead.Id, $"{user.Name} chuyển đổi thành khách hàng #{cust.Id}", user);
    Crud.LogActivity(db, "customer", cust.Id, $"Chuyển đổi từ khách tiềm năng #{lead.Id}", user);
    await db.SaveChangesAsync();
    await tx.CommitAsync();
    return new { customer_id = cust.Id, deal_id = deal?.Id };
});

// ---------------------------------------------------------------- dashboard
api.MapGet("/dashboard", async (HttpContext ctx, AppDb db) => await Dashboard.Build(await ctx.CurrentUser(db), db));

// ---------------------------------------------------------------- CSV import/export
var csvFields = new Dictionary<string, string[]>
{
    ["customer"] = ["name", "kind", "phone", "email", "company", "address", "source", "tags", "note"],
    ["lead"] = ["name", "phone", "email", "company", "source", "need", "status"],
};

api.MapGet("/export/{kind}", async (string kind, HttpContext ctx, AppDb db) =>
{
    var user = await ctx.CurrentUser(db);
    if (!csvFields.TryGetValue(kind, out var fields)) throw ApiError.NotFound("Not Found");
    var cols = new[] { "id" }.Concat(fields).Append("created_at").ToArray();
    var sb = new StringBuilder("﻿"); // BOM để Excel hiển thị đúng tiếng Việt
    Csv.Row(sb, cols);
    IEnumerable<object> rows = kind == "customer"
        ? await (user.SeesAll() ? db.Customers : db.Customers.Where(c => c.OwnerId == user.Id)).AsNoTracking().OrderBy(c => c.Id).ToListAsync()
        : await (user.SeesAll() ? db.Leads : db.Leads.Where(c => c.OwnerId == user.Id)).AsNoTracking().OrderBy(c => c.Id).ToListAsync();
    foreach (var r in rows)
        Csv.Row(sb, cols.Select(c => Csv.Py(r.GetType().GetProperty(Crud.Pascal(c))!.GetValue(r))));
    return Results.Text(sb.ToString(), "text/csv; charset=utf-8", Encoding.UTF8)
        .WithHeader("Content-Disposition", $"attachment; filename={kind}s.csv");
});

api.MapPost("/import/{kind}", async (string kind, HttpContext ctx, AppDb db) =>
{
    var user = await ctx.CurrentUser(db);
    if (!csvFields.TryGetValue(kind, out var fields)) throw ApiError.NotFound("Not Found");
    if (!ctx.Request.HasFormContentType) throw new ApiError(422, "file: Field required");
    var form = await ctx.Request.ReadFormAsync();
    var file = form.Files["file"] ?? throw new ApiError(422, "file: Field required");
    using var ms = new MemoryStream();
    await file.CopyToAsync(ms);
    var raw = new UTF8Encoding(false, false).GetString(ms.ToArray()).TrimStart('﻿');
    var records = Csv.Parse(raw);
    int ok = 0;
    var errors = new List<string>();
    if (records.Count > 0)
    {
        var header = records[0];
        for (var r = 1; r < records.Count; r++)
        {
            var i = r + 1;
            var row = records[r];
            if (row.Count == 0 || (row.Count == 1 && row[0] == "")) continue; // DictReader bỏ dòng trống
            var vals = new JsonObject();
            foreach (var k in fields)
            {
                var idx = header.IndexOf(k);
                var v = idx >= 0 && idx < row.Count ? row[idx].Trim() : "";
                if (v != "") vals[k] = v;
            }
            try
            {
                if (kind == "customer")
                {
                    var d = Csv.Validate<CustomerIn>(vals);
                    db.Customers.Add(new Customer { Name = d.Name!, Kind = d.Kind!, Phone = d.Phone, Email = d.Email, Company = d.Company, Address = d.Address, Source = d.Source, Tags = d.Tags, Note = d.Note, OwnerId = user.Id, CreatedAt = Clock.Now });
                }
                else
                {
                    var d = Csv.Validate<LeadIn>(vals);
                    db.Leads.Add(new Lead { Name = d.Name!, Phone = d.Phone, Email = d.Email, Company = d.Company, Source = d.Source, Need = d.Need, Status = d.Status!, OwnerId = user.Id, CreatedAt = Clock.Now });
                }
                ok++;
            }
            catch (ApiError e)
            {
                errors.Add($"Dòng {i}: {e.Detail.Split(':')[0]} không hợp lệ");
            }
        }
    }
    await db.SaveChangesAsync();
    return new { imported = ok, errors = errors.Take(50) };
});

// ---------------------------------------------------------------- public lead capture (form web)
api.MapPost("/public/leads", async (PublicLeadIn data, HttpContext ctx, AppDb db) =>
{
    var key = Environment.GetEnvironmentVariable("PUBLIC_LEAD_KEY") ?? "";
    if (key == "" || !AuthExt.SafeEquals(ctx.Request.Headers["x-api-key"].ToString(), key)) throw new ApiError(401, "API key không hợp lệ");
    data.Check();
    var lead = new Lead { Name = data.Name!, Phone = data.Phone, Email = data.Email, Company = data.Company, Need = data.Need, Source = data.Source, OwnerId = await PickOwner(db), CreatedAt = Clock.Now };
    db.Leads.Add(lead);
    await db.SaveChangesAsync();
    Crud.LogActivity(db, "lead", lead.Id, $"Khách tiềm năng mới từ nguồn {data.Source ?? "None"}", null);
    await db.SaveChangesAsync();
    return new { id = lead.Id };
});

/// Nhân viên sales đang hoạt động có ít khách tiềm năng mở nhất.
static async Task<int?> PickOwner(AppDb db)
{
    var sales = await db.Users.Where(u => u.Active && u.Role == "sales").OrderBy(u => u.Id).ToListAsync();
    if (sales.Count == 0) return null;
    var counts = await db.Leads.Where(l => l.Status == "new" || l.Status == "contacted").GroupBy(l => l.OwnerId)
        .Select(g => new { g.Key, N = g.Count() }).ToListAsync();
    return sales.OrderBy(u => counts.FirstOrDefault(c => c.Key == u.Id)?.N ?? 0).First().Id;
}

// ---------------------------------------------------------------- AI
static async Task<T> AiCall<T>(Func<Task<T>> fn)
{
    try { return await fn(); }
    catch (AiError e) { throw ApiError.Bad(e.Message); }
}

static async Task<JsonObject> ContextFor(string rtype, int rid, User user, AppDb db)
{
    var obj = await Get(db, rtype, rid);
    user.CheckAccess(obj);
    var d = J.Obj(obj);
    d.Remove("owner_id"); d.Remove("ai_reason");
    var acts = await db.Activities.Where(a => a.RelatedType == rtype && a.RelatedId == rid).OrderByDescending(a => a.Id).Take(30).ToListAsync();
    d["lich_su_tuong_tac"] = J.Node(acts.Select(a => new { loai = a.Kind, noi_dung = a.Content, luc = a.CreatedAt }).ToList());
    if (rtype == "customer")
        d["co_hoi"] = J.Node(await db.Deals.Where(x => x.CustomerId == rid).Select(x => new { ten = x.Title, gia_tri = x.Value, giai_doan = x.Stage }).ToListAsync());
    if (obj is Deal { CustomerId: int cid } && await db.Customers.FindAsync(cid) is { } c)
        d["khach_hang"] = J.Node(new { ten = c.Name, cong_ty = c.Company, email = c.Email });
    return d;
}

api.MapPost("/ai/score-lead/{leadId:int}", async (int leadId, HttpContext ctx, AppDb db, AiClient ai) =>
{
    var user = await ctx.CurrentUser(db);
    var c = await ContextFor("lead", leadId, user, db);
    var res = await AiCall(() => ai.ScoreLead(c));
    var lead = (await db.Leads.FindAsync(leadId))!;
    lead.Score = res.Int("score");
    lead.AiReason = $"{res.Str("reason")}\nĐề xuất: {res.Str("next_action")}";
    Crud.LogActivity(db, "lead", leadId, $"AI chấm điểm {res.Int("score")}/100", user);
    await db.SaveChangesAsync();
    return res;
});

api.MapPost("/ai/email/{rtype}/{rid:int}", async (string rtype, int rid, EmailIn data, HttpContext ctx, AppDb db, AiClient ai) =>
{
    var user = await ctx.CurrentUser(db);
    V.Req(data.Purpose, "purpose");
    if (rtype is not ("customer" or "lead" or "deal")) throw ApiError.NotFound("Not Found");
    var c = await ContextFor(rtype, rid, user, db);
    return new { text = await AiCall(() => ai.DraftEmail(c, data.Purpose!)) };
});

api.MapPost("/ai/summary/{rtype}/{rid:int}", async (string rtype, int rid, HttpContext ctx, AppDb db, AiClient ai) =>
{
    var user = await ctx.CurrentUser(db);
    if (rtype is not ("customer" or "lead" or "deal")) throw ApiError.NotFound("Not Found");
    var c = await ContextFor(rtype, rid, user, db);
    return new { text = await AiCall(() => ai.Summarize(c)) };
});

api.MapPost("/ai/ask", async (AskIn data, HttpContext ctx, AppDb db, AiClient ai) =>
{
    var user = await ctx.CurrentUser(db);
    V.Req(data.Question, "question", 1, 2000);
    var snap = await Dashboard.Build(user, db);
    snap.Remove("recent_activities");
    return new { text = await AiCall(() => ai.AskAssistant(data.Question!, snap)) };
});

app.Run();

static class ResultExt
{
    public static IResult WithHeader(this IResult r, string name, string value) => new HeaderResult(r, name, value);

    sealed class HeaderResult(IResult inner, string name, string value) : IResult
    {
        public Task ExecuteAsync(HttpContext ctx)
        {
            ctx.Response.Headers[name] = value;
            return inner.ExecuteAsync(ctx);
        }
    }
}
