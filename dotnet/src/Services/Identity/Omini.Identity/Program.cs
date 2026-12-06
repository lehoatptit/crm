// identity-service: đăng nhập, tài khoản nhân viên, nhóm (schema identity).
using Microsoft.EntityFrameworkCore;
using Omini.Shared.Ai;
using Omini.Shared.Data;
using Omini.Shared.Domain;
using Omini.Shared.Logging;
using Omini.Shared.Web;

var builder = WebApplication.CreateBuilder(args);
builder.AddOmini("identity");
builder.Services.AddScoped<AiClient>();
var app = builder.Build();
app.UseOmini();
var api = app.MapGroup("/api");

static object UserDict(User u) => J.Obj(u);

// ---------------------------------------------------------------- auth
api.MapPost("/auth/login", async (LoginIn data, HttpContext ctx, AppDb db) =>
{
    var email = (data.Email ?? "").ToLowerInvariant().Trim();
    var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email);
    var ip = ctx.Request.Headers["X-Real-IP"].FirstOrDefault() ?? ctx.Connection.RemoteIpAddress?.ToString();
    if (user is null || !user.Active || !Passwords.Verify(data.Password ?? "", user.PasswordHash))
    {
        OpsLog.Write(OpsLog.Agents, LogLevel.Warning, OpsLog.Line("agent.login_failed", OpsLog.Fields(new { email = email.Length > 200 ? email[..200] : email, ip })));
        throw new ApiError(401, "Sai email hoặc mật khẩu");
    }
    OpsLog.Agent("agent.login", user, kv: new { ip, ua = ServiceDefaults.Trunc(ctx.Request.Headers.UserAgent.ToString(), 120) });
    return Results.Json(new { token = Jwt.Create(user.Id), user = UserDict(user) }, J.Opts);
});

api.MapGet("/auth/me", async (HttpContext ctx, AppDb db, AiClient ai) =>
{
    var user = await ctx.CurrentUser(db);
    return J.Merge(user, new { ai_enabled = await ai.Enabled(), claim_mode = RoutingCfg.ClaimMode(await RoutingCfg.Load(db)) });
});

api.MapPost("/auth/password", async (PasswordIn data, HttpContext ctx, AppDb db) =>
{
    var user = await ctx.CurrentUser(db);
    V.Req(data.NewPassword, "new_password", 6);
    if (!Passwords.Verify(data.OldPassword ?? "", user.PasswordHash)) throw ApiError.Bad("Mật khẩu cũ không đúng");
    user.PasswordHash = Passwords.Hash(data.NewPassword!);
    await db.SaveChangesAsync();
    return new { ok = true };
});

// ---------------------------------------------------------------- users
api.MapGet("/users", async (HttpContext ctx, AppDb db) =>
{
    await ctx.CurrentUser(db);
    return (await db.Users.AsNoTracking().OrderBy(u => u.Id).ToListAsync()).Select(UserDict);
});

static void CheckUser(UserIn d)
{
    V.Req(d.Email, "email"); V.Req(d.Name, "name");
    V.OneOf(d.Role ?? "sales", "role", "admin", "manager", "leader", "sales");
    V.Opt(d.Skills, "skills", 400);
    V.Range(d.MaxChats, "max_chats", 1, 100);
}

api.MapPost("/users", async (UserIn data, HttpContext ctx, AppDb db) =>
{
    await ctx.RequireAdmin(db);
    CheckUser(data);
    if (string.IsNullOrEmpty(data.Password) || data.Password.Length < 6) throw ApiError.Bad("Mật khẩu tối thiểu 6 ký tự");
    var email = data.Email!.ToLowerInvariant().Trim();
    if (await db.Users.AnyAsync(u => u.Email == email)) throw ApiError.Bad("Email đã tồn tại");
    var u = new User
    {
        Email = email, Name = data.Name!, Role = data.Role ?? "sales", Active = data.Active ?? true, PasswordHash = Passwords.Hash(data.Password),
        TeamId = data.TeamId, Skills = data.Skills, MaxChats = data.MaxChats ?? 5, AcceptChats = data.AcceptChats ?? true, CreatedAt = Clock.Now,
    };
    db.Users.Add(u);
    await db.SaveChangesAsync();
    return UserDict(u);
});

api.MapPut("/users/{uid:int}", async (int uid, UserIn data, HttpContext ctx, AppDb db) =>
{
    var admin = await ctx.RequireAdmin(db);
    CheckUser(data);
    var u = await db.Users.FindAsync(uid) ?? throw ApiError.NotFound();
    var role = data.Role ?? "sales";
    var active = data.Active ?? true;
    if (u.Id == admin.Id && (role != "admin" || !active)) throw ApiError.Bad("Không thể tự hạ quyền hoặc khóa chính mình");
    u.Email = data.Email!.ToLowerInvariant().Trim(); u.Name = data.Name!; u.Role = role; u.Active = active;
    u.TeamId = data.TeamId; u.Skills = (data.Skills ?? "").Trim().NullIfEmpty();
    if (data.MaxChats is int m && m != 0) u.MaxChats = m;
    if (data.AcceptChats is bool a) u.AcceptChats = a;
    if (!string.IsNullOrEmpty(data.Password))
    {
        if (data.Password.Length < 6) throw ApiError.Bad("Mật khẩu tối thiểu 6 ký tự");
        u.PasswordHash = Passwords.Hash(data.Password);
    }
    await db.SaveChangesAsync();
    return UserDict(u);
});

// ---------------------------------------------------------------- teams
static void CheckTeam(TeamIn d)
{
    V.Req(d.Name, "name", 1, 200);
    V.Range(d.OverflowMinutes ?? 0, "overflow_minutes", 0, 1440);
}

api.MapGet("/teams", async (HttpContext ctx, AppDb db) =>
{
    await ctx.CurrentUser(db);
    var members = await db.Users.Where(u => u.Active).GroupBy(u => u.TeamId).Select(g => new { g.Key, N = g.Count() }).ToListAsync();
    return (await db.Teams.AsNoTracking().OrderBy(t => t.Name).ToListAsync())
        .Select(t => J.Merge(t, new { members = members.FirstOrDefault(m => m.Key == t.Id)?.N ?? 0 }));
});

api.MapPost("/teams", async (TeamIn data, HttpContext ctx, AppDb db) =>
{
    (await ctx.CurrentUser(db)).RequireLead();
    CheckTeam(data);
    var t = new Team { Name = data.Name!, Description = data.Description, OverflowTeamId = data.OverflowTeamId, OverflowMinutes = data.OverflowMinutes ?? 0, CreatedAt = Clock.Now };
    db.Teams.Add(t);
    await db.SaveChangesAsync();
    return J.Obj(t);
});

api.MapPut("/teams/{tid:int}", async (int tid, TeamIn data, HttpContext ctx, AppDb db) =>
{
    (await ctx.CurrentUser(db)).RequireLead();
    CheckTeam(data);
    var t = await db.Teams.FindAsync(tid) ?? throw ApiError.NotFound("Not Found");
    if (data.OverflowTeamId == tid) throw ApiError.Bad("Nhóm dự phòng phải khác nhóm hiện tại");
    t.Name = data.Name!; t.Description = data.Description; t.OverflowTeamId = data.OverflowTeamId; t.OverflowMinutes = data.OverflowMinutes ?? 0;
    await db.SaveChangesAsync();
    return J.Obj(t);
});

api.MapDelete("/teams/{tid:int}", async (int tid, HttpContext ctx, AppDb db) =>
{
    (await ctx.CurrentUser(db)).RequireLead();
    if (await db.Teams.FindAsync(tid) is { } t)
    {
        await db.Users.Where(u => u.TeamId == tid).ExecuteUpdateAsync(s => s.SetProperty(u => u.TeamId, (int?)null));
        await db.Teams.Where(x => x.OverflowTeamId == tid).ExecuteUpdateAsync(s => s.SetProperty(x => x.OverflowTeamId, (int?)null));
        await db.Conversations.Where(x => x.TeamId == tid).ExecuteUpdateAsync(s => s.SetProperty(x => x.TeamId, (int?)null));
        await db.RoutingRules.Where(x => x.TeamId == tid).ExecuteUpdateAsync(s => s.SetProperty(x => x.TeamId, (int?)null));
        db.Teams.Remove(t);
        await db.SaveChangesAsync();
    }
    return new { ok = true };
});

app.Run();

record LoginIn(string? Email, string? Password);
record PasswordIn(string? OldPassword, string? NewPassword);
record UserIn(string? Email, string? Name, string? Role, string? Password, bool? Active, int? TeamId, string? Skills, int? MaxChats, bool? AcceptChats);
record TeamIn(string? Name, string? Description, int? OverflowTeamId, int? OverflowMinutes);
