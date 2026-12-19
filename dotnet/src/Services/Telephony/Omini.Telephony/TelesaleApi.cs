using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Omini.Conversations;
using Omini.Shared.Data;
using Omini.Shared.Domain;
using Omini.Shared.Logging;
using Omini.Shared.Web;

namespace Omini.Telephony;

/// <summary>
/// /api/telesale — chiến dịch gọi ra, kho data &amp; phân bổ, màn «Gọi tiếp», kết quả cuộc gọi, lịch gọi lại, danh sách không gọi.
/// Cuộc gọi thật đi qua /api/calls (click-to-call hoặc softphone); ở đây ghi kết quả và tự lên lịch gọi lại.
/// </summary>
public static class TelesaleApi
{
    /// <summary>Kết quả cuộc gọi: mã · nhãn · loại (retry = gọi lại tự động, callback = hẹn giờ, positive = quan tâm, won = chốt, fail, dnc).</summary>
    public static readonly (string Code, string Label, string Kind)[] Outcomes =
    [
        ("noanswer", "Không nghe máy", "retry"),
        ("busy", "Máy bận", "retry"),
        ("wrong", "Sai số / thuê bao", "fail"),
        ("callback", "Hẹn gọi lại", "callback"),
        ("interested", "Quan tâm", "positive"),
        ("won", "Chốt đơn", "won"),
        ("rejected", "Từ chối", "fail"),
        ("dnc", "Không gọi lại nữa", "dnc"),
    ];
    static readonly string[] NotConnected = ["noanswer", "busy", "wrong"];
    static readonly string[] Positive = ["callback", "interested", "won"];
    static readonly TimeSpan LockStale = TimeSpan.FromMinutes(30);
    static readonly PbxCfg PhoneCfg = new(new Dictionary<string, string?>());

    static string Label(string? code) => Outcomes.FirstOrDefault(o => o.Code == code).Label ?? code ?? "";
    static string Kind(string code) => Outcomes.FirstOrDefault(o => o.Code == code).Kind ?? "";
    public static string? Norm(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        // Excel lưu số dạng 9.01234567E+8 hoặc mất số 0 đầu
        if ((s.Contains('E') || s.Contains('e')) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var dv)) s = dv.ToString("0", CultureInfo.InvariantCulture);
        var p = PhoneCfg.NormPhone(s);
        if (p is not null && p.Length == 9 && !p.StartsWith('0') && "35789".Contains(p[0])) p = "0" + p;
        return p;
    }
    static List<int> Members(TsCampaign c) =>
        (c.Members ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => int.TryParse(x, out var i) ? i : 0).Where(i => i > 0).Distinct().ToList();
    static bool IsMember(User u, TsCampaign c) => Members(c).Contains(u.Id);

    static DateTime? ParseLocal(string? s) =>
        DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? DateTime.SpecifyKind(d, DateTimeKind.Unspecified) - Clock.Vn : null;
    static DateOnly? ParseDate(string? s) => DateOnly.TryParse(s, CultureInfo.InvariantCulture, out var d) ? d : null;
    static string Hhmm(string? s, string dflt) => TimeOnly.TryParse(s, CultureInfo.InvariantCulture, out var t) ? t.ToString("HH:mm") : dflt;

    /// <summary>Đang được phép gọi không (trạng thái, ngày, khung giờ Việt Nam, Chủ nhật).</summary>
    static string? WindowError(TsCampaign c)
    {
        if (c.Status != "running") return c.Status == "paused" ? "Chiến dịch đang tạm dừng" : c.Status == "ended" ? "Chiến dịch đã kết thúc" : "Chiến dịch chưa chạy (đang ở bản nháp)";
        var now = Clock.VnNow;
        var today = DateOnly.FromDateTime(now);
        if (c.StartDate is { } s && today < s) return $"Chiến dịch bắt đầu từ {s:dd/MM/yyyy}";
        if (c.EndDate is { } e && today > e) return $"Chiến dịch đã hết hạn ngày {e:dd/MM/yyyy}";
        if (c.SkipSunday && now.DayOfWeek == DayOfWeek.Sunday) return "Chiến dịch không gọi vào Chủ nhật";
        var t = TimeOnly.FromDateTime(now);
        if (TimeOnly.TryParse(c.CallFrom, out var f) && TimeOnly.TryParse(c.CallTo, out var to) && (t < f || t > to))
            return $"Ngoài khung giờ được gọi ({c.CallFrom} – {c.CallTo})";
        return null;
    }

    /// <summary>Trả data đã chia mà chưa gọi quá hạn về kho chung; mở khóa data bị bỏ dở trên màn Gọi tiếp.</summary>
    static async Task Housekeep(AppDb db)
    {
        var now = Clock.Now;
        await db.TsContacts.Where(c => c.LockedBy != null && c.LockedAt < now - LockStale)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.LockedBy, (int?)null).SetProperty(c => c.LockedAt, (DateTime?)null));
        foreach (var (id, days) in await db.TsCampaigns.AsNoTracking().Where(c => c.Status == "running" && c.ReclaimDays > 0).Select(c => new { c.Id, c.ReclaimDays }).ToListAsync().ContinueWith(t => t.Result.Select(x => (x.Id, x.ReclaimDays))))
        {
            var cut = now - TimeSpan.FromDays(days);
            await db.TsContacts.Where(c => c.CampaignId == id && c.State == "new" && c.Attempts == 0 && c.AgentId != null && c.LockedBy == null && c.AssignedAt < cut)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.AgentId, (int?)null).SetProperty(c => c.AssignedAt, (DateTime?)null));
        }
    }

    static IQueryable<TsContact> Free(IQueryable<TsContact> q, int uid, DateTime now) =>
        q.Where(c => c.LockedBy == null || c.LockedBy == uid || c.LockedAt < now - LockStale);

    // ------------------------------------------------------------------ dữ liệu trả về
    static async Task<JsonObject> CampaignOut(AppDb db, TsCampaign c, Dictionary<int, string> names)
    {
        var d = J.Obj(c);
        d["fields"] = new JsonArray(FieldList(c.Fields).Select(x => (JsonNode)x).ToArray());
        var mem = Members(c);
        d["member_ids"] = new JsonArray(mem.Select(i => (JsonNode)i).ToArray());
        d["member_names"] = new JsonArray(mem.Select(i => (JsonNode?)names.Get(i)).Where(x => x is not null).ToArray());
        var st = await db.TsContacts.AsNoTracking().Where(x => x.CampaignId == c.Id)
            .GroupBy(x => new { x.State, Assigned = x.AgentId != null }).Select(g => new { g.Key.State, g.Key.Assigned, N = g.Count() }).ToListAsync();
        int S(string state, bool? assigned = null) => st.Where(x => x.State == state && (assigned is null || x.Assigned == assigned)).Sum(x => x.N);
        var att = await db.TsAttempts.AsNoTracking().Where(x => x.CampaignId == c.Id).GroupBy(x => x.Result).Select(g => new { g.Key, N = g.Count() }).ToListAsync();
        var total = st.Sum(x => x.N);
        var attempts = att.Sum(x => x.N);
        var connected = att.Where(x => !NotConnected.Contains(x.Key)).Sum(x => x.N);
        var touched = total - S("new");
        d["stats"] = J.Node(new
        {
            total, fresh = S("new", false), assigned = S("new", true), retry = S("retry"), callback = S("callback"), done = S("done"), dnc = S("dnc"),
            touched, progress = total == 0 ? 0 : Math.Round(100.0 * (S("done") + S("dnc")) / total, 1),
            called_pct = total == 0 ? 0 : Math.Round(100.0 * touched / total, 1),
            attempts, connected, connect_rate = attempts == 0 ? 0 : Math.Round(100.0 * connected / attempts, 1),
            won = att.Where(x => x.Key == "won").Sum(x => x.N), interested = att.Where(x => x.Key == "interested").Sum(x => x.N),
            results = att.ToDictionary(x => x.Key, x => x.N),
        });
        d["window_error"] = WindowError(c);
        return d;
    }

    static async Task<JsonObject> ContactOut(AppDb db, TsContact c, Dictionary<int, string> names, bool full = false)
    {
        var d = J.Obj(c);
        d.Remove("phone_tail");
        try { d["data"] = string.IsNullOrEmpty(c.Data) ? null : JsonNode.Parse(c.Data); } catch { d["data"] = null; }
        d["agent_name"] = names.Get(c.AgentId);
        d["state_label"] = c.State switch { "new" => "Chưa gọi", "retry" => "Gọi lại tự động", "callback" => "Hẹn gọi lại", "done" => "Đã xong", "dnc" => "Không gọi", _ => c.State };
        d["last_result_label"] = c.LastResult is null ? null : Label(c.LastResult);
        if (!full) return d;
        var camp = await db.TsCampaigns.AsNoTracking().FirstOrDefaultAsync(x => x.Id == c.CampaignId);
        d["campaign"] = camp is null ? null : J.Node(new { camp.Id, camp.Code, camp.Name, camp.Script, camp.MaxAttempts, fields = FieldList(camp.Fields) });
        var hist = await db.TsAttempts.AsNoTracking().Where(x => x.ContactId == c.Id).OrderByDescending(x => x.Id).Take(20).ToListAsync();
        d["history"] = new JsonArray(hist.Select(h => (JsonNode)J.Merge(h, new { result_label = Label(h.Result), agent_name = names.Get(h.AgentId) })).ToArray());
        if (c.CustomerId is int cid && await db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == cid) is { } cu)
            d["crm"] = J.Node(new { type = "customer", id = cu.Id, cu.Name, cu.Company, cu.Email, note = cu.Note, cu.Tags, cu.Vip, owner_name = names.Get(cu.OwnerId), status = (string?)null });
        else if (c.LeadId is int lid && await db.Leads.AsNoTracking().FirstOrDefaultAsync(x => x.Id == lid) is { } ld)
            d["crm"] = J.Node(new { type = "lead", id = ld.Id, ld.Name, ld.Company, ld.Email, note = ld.Need, tags = (string?)null, vip = false, owner_name = names.Get(ld.OwnerId), status = ld.Status });
        var calls = c.PhoneTail.Length >= 6
            ? await db.Calls.AsNoTracking().Where(x => x.Phone != null && x.Phone.EndsWith(c.PhoneTail) && x.State == "ended").OrderByDescending(x => x.StartedAt).Take(5).ToListAsync()
            : [];
        d["calls"] = new JsonArray(calls.Select(x => (JsonNode)J.Node(new
        {
            x.Id, x.Direction, x.Result, result_label = x.Result is null ? null : OmniCore.CallResults.GetValueOrDefault(x.Result, x.Result),
            started_at = J.Iso(x.StartedAt), x.TalkSec, agent_name = names.Get(x.AgentId), has_recording = !string.IsNullOrEmpty(x.Recording),
        })!).ToArray());
        return d;
    }

    static async Task<TsCampaign> Camp(AppDb db, int id) => await db.TsCampaigns.FirstOrDefaultAsync(c => c.Id == id) ?? throw ApiError.NotFound("Không tìm thấy chiến dịch");

    static void Apply(TsCampaign c, JsonObject b)
    {
        if (b.Has("name")) c.Name = V.Req(b.Str("name")?.Trim(), "name", 1, 200);
        if (b.Has("description")) c.Description = b.Str("description")?.Trim().Trunc(1000).NullIfEmpty();
        if (b.Has("status")) c.Status = V.OneOf(b.Str("status"), "status", "draft", "running", "paused", "ended");
        if (b.Has("start_date")) c.StartDate = ParseDate(b.Str("start_date"));
        if (b.Has("end_date")) c.EndDate = ParseDate(b.Str("end_date"));
        if (b.Has("member_ids"))
            c.Members = string.Join(",", (b["member_ids"] as JsonArray ?? []).Select(n => int.TryParse(n?.ToString(), out var i) ? i : 0).Where(i => i > 0).Distinct()).NullIfEmpty();
        if (b.Has("script")) c.Script = b.Str("script")?.Trim().Trunc(20000).NullIfEmpty();
        if (b.Has("fields"))
        {
            var fl = (b["fields"] as JsonArray ?? []).Select(x => x?.ToString().Trim() ?? "").Where(x => x != "").Select(x => x.Trunc(60)).Distinct().Take(30).ToList();
            c.Fields = fl.Count > 0 ? J.Dumps(fl) : null;
        }
        if (b.Has("max_attempts")) c.MaxAttempts = V.Range(b.Int("max_attempts") ?? 3, "max_attempts", 1, 20);
        if (b.Has("retry_minutes")) c.RetryMinutes = V.Range(b.Int("retry_minutes") ?? 120, "retry_minutes", 5, 10080);
        if (b.Has("reclaim_days")) c.ReclaimDays = V.Range(b.Int("reclaim_days") ?? 3, "reclaim_days", 0, 365);
        if (b.Has("daily_cap")) c.DailyCap = V.Range(b.Int("daily_cap") ?? 0, "daily_cap", 0, 5000);
        if (b.Has("call_from")) c.CallFrom = Hhmm(b.Str("call_from"), "08:00");
        if (b.Has("call_to")) c.CallTo = Hhmm(b.Str("call_to"), "20:00");
        if (b.Has("skip_sunday")) c.SkipSunday = b.Truthy("skip_sunday");
        if (c.StartDate is { } s && c.EndDate is { } e && e < s) throw new ApiError(422, "end_date: Ngày kết thúc trước ngày bắt đầu");
        c.UpdatedAt = Clock.Now;
    }

    /// <summary>Bảng tra số → khách hàng / khách tiềm năng (9 số cuối), dùng khi nhập data hàng loạt.</summary>
    static async Task<(Dictionary<string, int> Cust, Dictionary<string, int> Leads)> CrmIndex(AppDb db)
    {
        var cust = new Dictionary<string, int>();
        foreach (var x in await db.Customers.AsNoTracking().Where(c => c.Phone != null).OrderByDescending(c => c.Id).Select(c => new { c.Id, c.Phone }).ToListAsync())
            cust[OmniCore.PhoneTail(x.Phone)] = x.Id;
        var leads = new Dictionary<string, int>();
        foreach (var x in await db.Leads.AsNoTracking().Where(c => c.Phone != null).OrderBy(c => c.Id).Select(c => new { c.Id, c.Phone }).ToListAsync())
            leads[OmniCore.PhoneTail(x.Phone)] = x.Id;
        return (cust, leads);
    }

    record ImportRow(string? Name, string? Phone, string? Email, string? Info, string? Source, int? LeadId, int? CustomerId)
    {
        public int Line { get; init; }
        public string? Phone2 { get; init; }
        public string? ExternalId { get; init; }
        public string? Agent { get; init; }
        public Dictionary<string, string>? Data { get; init; }
    }

    /// <summary>Cách phân bổ khi nhập: pool = kho chung · even = chia đều · quota = theo số lượng từng người · column = theo cột "Nhân viên phụ trách" trong tệp · agent = giao hết cho một người.</summary>
    record ImportOpts(string Mode, List<int> AgentIds, List<(int Agent, int Count)> Quotas, bool DryRun, List<string> Fields);

    static ImportOpts Opts(JsonObject b)
    {
        static List<int> Ids(JsonNode? n) => (n as JsonArray ?? []).Select(x => int.TryParse(x?.ToString(), out var i) ? i : 0).Where(i => i > 0).Distinct().ToList();
        var mode = b.Str("mode") ?? (b.Int("assign_to") is not null ? "agent" : "pool");
        var agents = Ids(b["agent_ids"]);
        if (b.Int("assign_to") is int one) agents = [one];
        var quotas = (b["quotas"] as JsonObject ?? []).Select(kv => (int.TryParse(kv.Key, out var k) ? k : 0, int.TryParse(kv.Value?.ToString(), out var n) ? n : 0))
            .Where(x => x.Item1 > 0 && x.Item2 > 0).ToList();
        var fields = (b["fields"] as JsonArray ?? []).Select(x => x?.ToString().Trim() ?? "").Where(x => x.Length > 0).Select(x => x.Trunc(60)).Distinct().Take(30).ToList();
        return new ImportOpts(mode, agents, quotas, b.Truthy("dry_run"), fields);
    }

    static ImportRow RowOf(JsonObject r, int i)
    {
        Dictionary<string, string>? data = null;
        if (r["data"] is JsonObject d && d.Count > 0)
            data = d.Where(kv => kv.Value is not null && kv.Value.ToString().Trim() != "").Take(30)
                .ToDictionary(kv => kv.Key.Trim().Trunc(60), kv => kv.Value!.ToString().Trim().Trunc(500));
        return new ImportRow(r.Str("name"), r.Str("phone"), r.Str("email"), r.Str("info"), r.Str("source"), null, null)
        {
            Line = r.Int("line") ?? i + 1, Phone2 = r.Str("phone2"), ExternalId = r.Str("external_id"), Agent = r.Str("agent"), Data = data,
        };
    }

    static List<string> FieldList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return (JsonNode.Parse(json) as JsonArray ?? []).Select(x => x?.ToString() ?? "").Where(x => x != "").ToList(); } catch { return []; }
    }

    static async Task<JsonObject> Import(AppDb db, User u, TsCampaign camp, List<ImportRow> rows, string? source, ImportOpts o)
    {
        if (rows.Count > 50000) throw ApiError.Bad("Tối đa 50.000 dòng mỗi lần nhập — chia tệp nhỏ hơn");
        var existing = camp.Id == 0 ? [] : (await db.TsContacts.AsNoTracking().Where(c => c.CampaignId == camp.Id).Select(c => c.PhoneTail).ToListAsync()).ToHashSet();
        var dnc = (await db.TsDnc.AsNoTracking().Select(x => x.PhoneTail).ToListAsync()).ToHashSet();
        var running = db.TsCampaigns.Where(c => c.Status == "running" && c.Id != camp.Id).Select(c => c.Id);
        var other = (await db.TsContacts.AsNoTracking().Where(x => running.Contains(x.CampaignId) && (x.State == "new" || x.State == "retry" || x.State == "callback"))
            .Select(x => x.PhoneTail).ToListAsync()).ToHashSet();
        var (cust, leads) = await CrmIndex(db);
        var users = await db.Users.AsNoTracking().Where(x => x.Active).Select(x => new { x.Id, x.Email, x.Name }).ToListAsync();
        var byKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var x in users) { byKey.TryAdd(x.Email, x.Id); byKey.TryAdd(x.Name.Trim(), x.Id); byKey.TryAdd(x.Id.ToString(), x.Id); }
        var names = users.ToDictionary(x => x.Id, x => x.Name);

        int dupFile = 0, dupCamp = 0, invalid = 0, blocked = 0, linked = 0, inOther = 0, unmatched = 0;
        var issues = new JsonArray();
        void Issue(ImportRow r, string reason) { if (issues.Count < 300) issues.Add(J.Node(new { line = r.Line, name = r.Name, phone = r.Phone, reason })); }
        var seen = new HashSet<string>();
        var now = Clock.Now;
        var ok = new List<(TsContact C, string? Agent)>();
        foreach (var r in rows)
        {
            var phone = Norm(r.Phone);
            var tail = OmniCore.PhoneTail(phone);
            if (phone is null || tail.Length < 9) { invalid++; Issue(r, string.IsNullOrWhiteSpace(r.Phone) ? "Thiếu số điện thoại" : "Số điện thoại không hợp lệ"); continue; }
            if (!seen.Add(tail)) { dupFile++; Issue(r, "Trùng số với dòng khác trong tệp"); continue; }
            if (existing.Contains(tail)) { dupCamp++; Issue(r, "Đã có trong chiến dịch"); continue; }
            if (dnc.Contains(tail)) { blocked++; Issue(r, "Thuộc danh sách không gọi"); continue; }
            if (other.Contains(tail)) inOther++;
            var c = new TsContact
            {
                CampaignId = camp.Id, Phone = phone, PhoneTail = tail, Name = (r.Name?.Trim()).NullIfEmpty()?.Trunc(200) ?? phone,
                Phone2 = Norm(r.Phone2) is { } p2 && OmniCore.PhoneTail(p2) != tail ? p2 : null,
                ExternalId = r.ExternalId?.Trim().Trunc(64).NullIfEmpty(),
                Email = r.Email?.Trim().Trunc(200).NullIfEmpty(), Info = r.Info?.Trim().Trunc(1000).NullIfEmpty(),
                Source = (r.Source.NullIfEmpty() ?? source)?.Trim().Trunc(100).NullIfEmpty(),
                Data = r.Data is { Count: > 0 } ? J.Dumps(r.Data) : null,
                CustomerId = r.CustomerId ?? (cust.TryGetValue(tail, out var ci) ? ci : null),
                CreatedAt = now, UpdatedAt = now,
            };
            if (c.CustomerId is null) c.LeadId = r.LeadId ?? (leads.TryGetValue(tail, out var li) ? li : null);
            if (c.CustomerId is not null || c.LeadId is not null) linked++;
            ok.Add((c, r.Agent?.Trim().NullIfEmpty()));
        }

        // phân bổ
        var mode = o.Mode;
        switch (mode)
        {
            case "agent" when o.AgentIds.Count > 0:
                foreach (var x in ok) x.C.AgentId = o.AgentIds[0];
                break;
            case "even" when o.AgentIds.Count > 0:
            {
                // người đang giữ ít data chưa gọi được chia trước
                var held = camp.Id == 0 ? [] : await db.TsContacts.AsNoTracking().Where(x => x.CampaignId == camp.Id && x.State == "new" && x.AgentId != null)
                    .GroupBy(x => x.AgentId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
                var order = o.AgentIds.OrderBy(a => held.GetValueOrDefault(a)).ToList();
                for (var i = 0; i < ok.Count; i++) ok[i].C.AgentId = order[i % order.Count];
                break;
            }
            case "quota":
            {
                var i = 0;
                foreach (var (agent, count) in o.Quotas)
                    for (var k = 0; k < count && i < ok.Count; k++, i++) ok[i].C.AgentId = agent;
                break;
            }
            case "column":
                foreach (var x in ok)
                {
                    if (x.Agent is null) continue;
                    if (byKey.TryGetValue(x.Agent, out var a)) x.C.AgentId = a; else unmatched++;
                }
                break;
            default: mode = "pool"; break;
        }
        foreach (var x in ok.Where(x => x.C.AgentId is not null)) x.C.AssignedAt = now;
        var alloc = ok.Where(x => x.C.AgentId is not null).GroupBy(x => x.C.AgentId!.Value)
            .Select(g => new { agent_id = g.Key, agent_name = names.GetValueOrDefault(g.Key), count = g.Count() }).OrderByDescending(x => x.count).ToList();
        var pool = ok.Count(x => x.C.AgentId is null);

        if (!o.DryRun && camp.Id > 0 && ok.Count > 0)
        {
            // người được giao tự vào danh sách nhân viên của chiến dịch; ghi nhớ các trường thông tin thêm
            var mem = Members(camp);
            foreach (var a in alloc.Select(x => x.agent_id)) if (!mem.Contains(a)) mem.Add(a);
            var tracked = await db.TsCampaigns.FirstAsync(x => x.Id == camp.Id);
            tracked.Members = string.Join(",", mem).NullIfEmpty();
            var fl = FieldList(tracked.Fields);
            foreach (var f in o.Fields.Concat(ok.SelectMany(x => x.C.Data is null ? [] : (JsonNode.Parse(x.C.Data) as JsonObject ?? []).Select(kv => kv.Key)).Distinct()))
                if (!fl.Contains(f) && fl.Count < 30) fl.Add(f);
            tracked.Fields = fl.Count > 0 ? J.Dumps(fl) : null;
            tracked.UpdatedAt = now;
            await db.SaveChangesAsync();
            foreach (var chunk in ok.Select(x => x.C).Chunk(1000))
            {
                db.TsContacts.AddRange(chunk);
                await db.SaveChangesAsync();
                db.ChangeTracker.Clear();
            }
            OpsLog.Agent("telesale.import", u, kv: new { campaign = camp.Id, added = ok.Count, mode, dupFile, dupCamp, invalid, blocked, linked });
        }
        return J.Node(new
        {
            dry_run = o.DryRun, total = rows.Count, added = ok.Count, valid = ok.Count, duplicate = dupFile + dupCamp, duplicate_in_file = dupFile, duplicate_in_campaign = dupCamp,
            invalid, dnc = blocked, linked, in_other_campaigns = inOther, unmatched_agents = unmatched, mode, allocation = alloc, pool, issues,
        })!.AsObject();
    }

    // ------------------------------------------------------------------ chọn data kế tiếp cho nhân viên
    static async Task<TsContact?> PickNext(AppDb db, User u, TsCampaign camp)
    {
        var now = Clock.Now;
        var dnc = db.TsDnc.Select(x => x.PhoneTail);
        var mine = db.TsContacts.Where(c => c.CampaignId == camp.Id);
        var capReached = false;
        if (camp.DailyCap > 0)
        {
            var since = Clock.VnMidnightUtc();
            capReached = await mine.CountAsync(c => c.AgentId == u.Id && c.AssignedAt >= since) >= camp.DailyCap;
        }
        for (var tries = 0; tries < 8; tries++)
        {
            var q = Free(mine, u.Id, now);
            var cand = await q.Where(c => c.AgentId == u.Id && (c.State == "callback" || c.State == "retry") && c.NextCallAt <= now).OrderBy(c => c.NextCallAt).FirstOrDefaultAsync()
                       ?? await q.Where(c => c.AgentId == u.Id && c.State == "new" && (c.NextCallAt == null || c.NextCallAt <= now)).OrderBy(c => c.NextCallAt).ThenBy(c => c.Id).FirstOrDefaultAsync()
                       ?? (capReached ? null : await q.Where(c => c.AgentId == null && c.State == "new" && (c.NextCallAt == null || c.NextCallAt <= now)).OrderBy(c => c.Id).FirstOrDefaultAsync());
            if (cand is null) return null;
            if (await dnc.AnyAsync(t => t == cand.PhoneTail))
            {
                cand.State = "dnc"; cand.UpdatedAt = now; cand.LockedBy = null;
                await db.SaveChangesAsync();
                continue;
            }
            // giành khóa (nhiều nhân viên bấm cùng lúc)
            var id = cand.Id;
            var n = await db.TsContacts.Where(c => c.Id == id && (c.LockedBy == null || c.LockedBy == u.Id || c.LockedAt < now - LockStale) && (c.AgentId == null || c.AgentId == u.Id))
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.LockedBy, u.Id).SetProperty(c => c.LockedAt, now)
                    .SetProperty(c => c.AgentId, u.Id).SetProperty(c => c.AssignedAt, c => c.AssignedAt ?? now));
            if (n == 1) { await db.Entry(cand).ReloadAsync(); return cand; }
            db.Entry(cand).State = EntityState.Detached;
        }
        return null;
    }

    static async Task ReleaseMyLocks(AppDb db, int uid, int? exceptId = null) =>
        await db.TsContacts.Where(c => c.LockedBy == uid && c.Id != (exceptId ?? 0))
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.LockedBy, (int?)null).SetProperty(c => c.LockedAt, (DateTime?)null));

    // ------------------------------------------------------------------ API
    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/telesale");

        g.MapGet("/outcomes", () => Results.Json(Outcomes.Select(o => new { code = o.Code, label = o.Label, kind = o.Kind }), J.Opts));

        // số trên menu: cuộc gọi lại đã đến giờ của tôi
        g.MapGet("/badge", async (HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            var now = Clock.Now;
            var due = await db.TsContacts.AsNoTracking().CountAsync(x => x.AgentId == u.Id && (x.State == "callback" || x.State == "retry") && x.NextCallAt <= now);
            var running = await db.TsCampaigns.AsNoTracking().Where(c => c.Status == "running").Select(c => c.Members).ToListAsync();
            var member = running.Any(m => ("," + (m ?? "") + ",").Contains("," + u.Id + ","));
            return Results.Json(new { due, member }, J.Opts);
        });

        // ============================================================ chiến dịch
        g.MapGet("/campaigns", async (HttpContext ctx, AppDb db, string? status) =>
        {
            var u = await ctx.CurrentUser(db);
            await Housekeep(db);
            var q = db.TsCampaigns.AsNoTracking();
            if (!string.IsNullOrEmpty(status)) q = q.Where(c => c.Status == status);
            var list = await q.OrderBy(c => c.Status == "running" ? 0 : c.Status == "paused" ? 1 : c.Status == "draft" ? 2 : 3).ThenByDescending(c => c.Id).ToListAsync();
            if (!u.SeesAll()) list = list.Where(c => IsMember(u, c)).ToList();
            var names = await db.UserNames();
            var arr = new JsonArray();
            foreach (var c in list) arr.Add(await CampaignOut(db, c, names));
            var counts = await db.TsCampaigns.AsNoTracking().GroupBy(c => c.Status).Select(x => new { x.Key, N = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            return Results.Json(new { items = arr, counts }, J.Opts);
        });

        g.MapGet("/campaigns/{id:int}", async (int id, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            var c = await Camp(db, id);
            if (!u.SeesAll() && !IsMember(u, c)) throw ApiError.Forbidden();
            var names = await db.UserNames();
            var d = await CampaignOut(db, c, names);
            var since = Clock.VnMidnightUtc();
            var byAgent = await db.TsContacts.AsNoTracking().Where(x => x.CampaignId == id && x.AgentId != null)
                .GroupBy(x => x.AgentId).Select(x => new { Agent = x.Key, Held = x.Count(y => y.State == "new"), Pending = x.Count(y => y.State == "retry" || y.State == "callback"), Done = x.Count(y => y.State == "done" || y.State == "dnc") }).ToListAsync();
            var attAgent = await db.TsAttempts.AsNoTracking().Where(x => x.CampaignId == id)
                .GroupBy(x => x.AgentId).Select(x => new
                {
                    Agent = x.Key, Attempts = x.Count(), Today = x.Count(y => y.CreatedAt >= since),
                    Connected = x.Count(y => !NotConnected.Contains(y.Result)), Won = x.Count(y => y.Result == "won"), Talk = x.Sum(y => y.TalkSec),
                }).ToListAsync();
            var agents = byAgent.Select(x => x.Agent).Concat(attAgent.Select(x => x.Agent)).Concat(Members(c).Select(i => (int?)i)).Where(x => x is not null).Distinct();
            d["agents"] = new JsonArray(agents.Select(a =>
            {
                var h = byAgent.FirstOrDefault(x => x.Agent == a);
                var t = attAgent.FirstOrDefault(x => x.Agent == a);
                return (JsonNode)J.Node(new
                {
                    agent_id = a, agent_name = names.Get(a), member = Members(c).Contains(a!.Value),
                    held = h?.Held ?? 0, pending = h?.Pending ?? 0, done = h?.Done ?? 0,
                    attempts = t?.Attempts ?? 0, today = t?.Today ?? 0, connected = t?.Connected ?? 0, won = t?.Won ?? 0, talk_sec = t?.Talk ?? 0,
                })!;
            }).OrderByDescending(x => x!["attempts"]!.GetValue<int>()).ToArray());
            return Results.Json(d, J.Opts);
        });

        g.MapPost("/campaigns", async (JsonObject b, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            u.RequireLead();
            var c = new TsCampaign { CreatedBy = u.Id, CreatedAt = Clock.Now };
            if (!b.Has("name")) throw new ApiError(422, "name: Nhập tên chiến dịch");
            Apply(c, b);
            await using var tx = await db.Database.BeginTransactionAsync();
            db.TsCampaigns.Add(c);
            await db.SaveChangesAsync();
            c.Code = $"CD{Clock.VnNow:yyMM}-{c.Id:D4}";
            await db.SaveChangesAsync();
            JsonObject? imported = null;
            if (b["import"] is JsonObject imp && imp["rows"] is JsonArray arr && arr.Count > 0)
            {
                var rows = arr.OfType<JsonObject>().Select(RowOf).ToList();
                var o = Opts(imp) with { DryRun = false };
                imported = await Import(db, u, c, rows, imp.Str("source"), o);
                c = await db.TsCampaigns.AsNoTracking().FirstAsync(x => x.Id == c.Id);
            }
            await tx.CommitAsync();
            OpsLog.Agent("telesale.campaign.create", u, kv: new { campaign = c.Id, c.Name, c.Code, imported = imported?["added"]?.GetValue<int>() ?? 0 });
            var res = await CampaignOut(db, c, await db.UserNames());
            res["import"] = imported;
            return Results.Json(res, J.Opts);
        });

        g.MapPut("/campaigns/{id:int}", async (int id, JsonObject b, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            u.RequireLead();
            var c = await Camp(db, id);
            Apply(c, b);
            await db.SaveChangesAsync();
            return Results.Json(await CampaignOut(db, c, await db.UserNames()), J.Opts);
        });

        g.MapDelete("/campaigns/{id:int}", async (int id, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            u.RequireLead();
            var c = await Camp(db, id);
            await db.TsAttempts.Where(x => x.CampaignId == id).ExecuteDeleteAsync();
            await db.TsDailyStats.Where(x => x.CampaignId == id).ExecuteDeleteAsync();
            await db.TsContacts.Where(x => x.CampaignId == id).ExecuteDeleteAsync();
            db.TsCampaigns.Remove(c);
            await db.SaveChangesAsync();
            OpsLog.Agent("telesale.campaign.delete", u, LogLevel.Warning, new { campaign = id, c.Name });
            return Results.Json(new { ok = true }, J.Opts);
        });

        // ============================================================ kho data
        // kiểm tra danh sách trước khi tạo chiến dịch / nhập (không ghi gì)
        g.MapPost("/validate", async (JsonObject b, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            u.RequireLead();
            var camp = b.Int("campaign_id") is int cid ? await Camp(db, cid) : new TsCampaign { Id = 0, Name = "" };
            var rows = (b["rows"] as JsonArray ?? []).OfType<JsonObject>().Select(RowOf).ToList();
            if (rows.Count == 0) throw ApiError.Bad("Không có dòng dữ liệu nào");
            return Results.Json(await Import(db, u, camp, rows, b.Str("source"), Opts(b) with { DryRun = true }), J.Opts);
        });

        // đọc tệp Excel (.xlsx) → bảng ô (CSV được đọc ngay trên trình duyệt)
        g.MapPost("/parse-file", async (HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            u.RequireLead();
            if (!ctx.Request.HasFormContentType) throw ApiError.Bad("Chưa chọn tệp");
            var form = await ctx.Request.ReadFormAsync();
            var f = form.Files.FirstOrDefault() ?? throw ApiError.Bad("Chưa chọn tệp");
            if (f.Length > 25 * 1024 * 1024) throw ApiError.Bad("Tệp quá lớn (tối đa 25 MB)");
            await using var st = f.OpenReadStream();
            var ms = new MemoryStream();
            await st.CopyToAsync(ms);
            ms.Position = 0;
            try
            {
                var (sheet, rows) = Xlsx.Read(ms, 50001, 60);
                return Results.Json(new { sheet, rows }, J.Opts);
            }
            catch (Exception e) when (e is InvalidDataException or System.Xml.XmlException or KeyNotFoundException)
            {
                throw ApiError.Bad("Không đọc được tệp Excel — hãy lưu lại dạng .xlsx hoặc CSV UTF-8");
            }
        }).DisableAntiforgery();

        g.MapPost("/campaigns/{id:int}/import", async (int id, JsonObject b, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            u.RequireLead();
            var c = await Camp(db, id);
            var rows = (b["rows"] as JsonArray ?? []).OfType<JsonObject>().Select(RowOf).ToList();
            if (rows.Count == 0) throw ApiError.Bad("Không có dòng dữ liệu nào");
            return Results.Json(await Import(db, u, c, rows, b.Str("source"), Opts(b)), J.Opts);
        });

        g.MapPost("/campaigns/{id:int}/import-crm", async (int id, JsonObject b, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            u.RequireLead();
            var c = await Camp(db, id);
            var limit = Math.Clamp(b.Int("limit") ?? 1000, 1, 50000);
            var status = b.Str("status").NullIfEmpty();
            var src = b.Str("source").NullIfEmpty();
            var owner = b.Int("owner_id");
            List<ImportRow> rows;
            if (b.Str("kind") == "customers")
            {
                var q = db.Customers.AsNoTracking().Where(x => x.Phone != null && x.Phone != "");
                if (src is not null) q = q.Where(x => x.Source != null && EF.Functions.ILike(x.Source, $"%{src}%"));
                if (owner is int o) q = q.Where(x => x.OwnerId == o);
                if (b.Truthy("vip")) q = q.Where(x => x.Vip);
                rows = (await q.OrderByDescending(x => x.Id).Take(limit).ToListAsync())
                    .Select(x => new ImportRow(x.Name, x.Phone, x.Email, string.Join(" · ", new[] { x.Company, x.Address, x.Tags }.Where(s => !string.IsNullOrWhiteSpace(s))), x.Source ?? "Khách hàng", null, x.Id)).ToList();
            }
            else
            {
                var q = db.Leads.AsNoTracking().Where(x => x.Phone != null && x.Phone != "");
                if (status is not null) q = q.Where(x => x.Status == status);
                if (src is not null) q = q.Where(x => x.Source != null && EF.Functions.ILike(x.Source, $"%{src}%"));
                if (owner is int o) q = q.Where(x => x.OwnerId == o);
                rows = (await q.OrderByDescending(x => x.Id).Take(limit).ToListAsync())
                    .Select(x => new ImportRow(x.Name, x.Phone, x.Email, string.Join(" · ", new[] { x.Company, x.Need }.Where(s => !string.IsNullOrWhiteSpace(s))), x.Source ?? "Khách tiềm năng", x.Id, null)).ToList();
            }
            if (rows.Count == 0) throw ApiError.Bad("Không có bản ghi nào có số điện thoại khớp bộ lọc");
            return Results.Json(await Import(db, u, c, rows, null, Opts(b)), J.Opts);
        });

        g.MapGet("/campaigns/{id:int}/contacts", async (int id, HttpContext ctx, AppDb db, string? state, int? agent_id, string? q, string? result, int? page, int? size) =>
        {
            var u = await ctx.CurrentUser(db);
            var c = await Camp(db, id);
            if (!u.SeesAll() && !IsMember(u, c)) throw ApiError.Forbidden();
            var query = db.TsContacts.AsNoTracking().Where(x => x.CampaignId == id);
            if (!u.SeesAll()) query = query.Where(x => x.AgentId == u.Id);
            if (state == "unassigned") query = query.Where(x => x.State == "new" && x.AgentId == null);
            else if (state == "assigned") query = query.Where(x => x.State == "new" && x.AgentId != null);
            else if (!string.IsNullOrEmpty(state)) query = query.Where(x => x.State == state);
            if (agent_id is int a) query = a == 0 ? query.Where(x => x.AgentId == null) : query.Where(x => x.AgentId == a);
            if (!string.IsNullOrEmpty(result)) query = query.Where(x => x.LastResult == result);
            if (!string.IsNullOrWhiteSpace(q))
            {
                var tail = OmniCore.PhoneTail(q);
                var like = $"%{q.Trim()}%";
                query = query.Where(x => (tail.Length >= 3 && (x.Phone.Contains(tail) || (x.Phone2 != null && x.Phone2.Contains(tail)))) || EF.Functions.ILike(x.Name, like)
                    || (x.ExternalId != null && EF.Functions.ILike(x.ExternalId, like)) || (x.Source != null && EF.Functions.ILike(x.Source, like)));
            }
            var total = await query.CountAsync();
            var sz = Math.Clamp(size ?? 50, 1, 500);
            var pg = Math.Max(page ?? 1, 1);
            var items = await query.OrderByDescending(x => x.UpdatedAt).ThenByDescending(x => x.Id).Skip((pg - 1) * sz).Take(sz).ToListAsync();
            var names = await db.UserNames();
            var arr = new JsonArray();
            foreach (var x in items) arr.Add(await ContactOut(db, x, names));
            return Results.Json(new { items = arr, total, page = pg, size = sz }, J.Opts);
        });

        // chia đều data chưa giao cho nhân viên
        g.MapPost("/campaigns/{id:int}/distribute", async (int id, JsonObject b, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            u.RequireLead();
            var c = await Camp(db, id);
            var agents = (b["agent_ids"] as JsonArray ?? []).Select(n => int.TryParse(n?.ToString(), out var i) ? i : 0).Where(i => i > 0).Distinct().ToList();
            if (agents.Count == 0) agents = Members(c);
            if (agents.Count == 0) throw ApiError.Bad("Chưa chọn nhân viên nhận data (hoặc thêm nhân viên vào chiến dịch)");
            var per = b.Int("per_agent") is int p && p > 0 ? p : int.MaxValue;
            var ids = await db.TsContacts.Where(x => x.CampaignId == id && x.State == "new" && x.AgentId == null && x.LockedBy == null)
                .OrderBy(x => x.Id).Select(x => x.Id).Take(per == int.MaxValue ? int.MaxValue : per * agents.Count).ToListAsync();
            var now = Clock.Now;
            var result = new Dictionary<int, int>();
            for (var i = 0; i < agents.Count; i++)
            {
                var mine = ids.Where((_, k) => k % agents.Count == i).ToList();
                if (mine.Count == 0) continue;
                var a = agents[i];
                foreach (var chunk in mine.Chunk(2000))
                    await db.TsContacts.Where(x => chunk.Contains(x.Id) && x.AgentId == null)
                        .ExecuteUpdateAsync(s => s.SetProperty(x => x.AgentId, a).SetProperty(x => x.AssignedAt, now).SetProperty(x => x.UpdatedAt, now));
                result[a] = mine.Count;
            }
            var names = await db.UserNames();
            OpsLog.Agent("telesale.distribute", u, kv: new { campaign = id, total = ids.Count, agents = agents.Count });
            return Results.Json(new { total = ids.Count, agents = result.Select(x => new { agent_id = x.Key, agent_name = names.Get(x.Key), count = x.Value }) }, J.Opts);
        });

        // thu hồi data chưa gọi về kho chung
        g.MapPost("/campaigns/{id:int}/reclaim", async (int id, JsonObject b, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            u.RequireLead();
            await Camp(db, id);
            var q = db.TsContacts.Where(x => x.CampaignId == id && x.AgentId != null && x.LockedBy == null);
            var scope = b.Str("scope") ?? "new";
            q = scope == "pending" ? q.Where(x => x.State == "new" || x.State == "retry" || x.State == "callback") : q.Where(x => x.State == "new");
            if (b.Int("agent_id") is int a) q = q.Where(x => x.AgentId == a);
            if (b.Int("idle_days") is int d && d > 0) { var cut = Clock.Now - TimeSpan.FromDays(d); q = q.Where(x => x.AssignedAt < cut); }
            var n = await q.ExecuteUpdateAsync(s => s.SetProperty(x => x.AgentId, (int?)null).SetProperty(x => x.AssignedAt, (DateTime?)null).SetProperty(x => x.UpdatedAt, Clock.Now));
            OpsLog.Agent("telesale.reclaim", u, kv: new { campaign = id, n });
            return Results.Json(new { reclaimed = n }, J.Opts);
        });

        // thao tác hàng loạt trên data
        g.MapPost("/contacts/bulk", async (JsonObject b, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            u.RequireLead();
            var ids = (b["ids"] as JsonArray ?? []).Select(n => int.TryParse(n?.ToString(), out var i) ? i : 0).Where(i => i > 0).Distinct().ToList();
            if (ids.Count == 0) throw ApiError.Bad("Chưa chọn data");
            var q = db.TsContacts.Where(x => ids.Contains(x.Id));
            var now = Clock.Now;
            var n = b.Str("action") switch
            {
                "assign" => b.Int("agent_id") is int a
                    ? await q.ExecuteUpdateAsync(s => s.SetProperty(x => x.AgentId, a).SetProperty(x => x.AssignedAt, now).SetProperty(x => x.UpdatedAt, now))
                    : throw ApiError.Bad("Chọn nhân viên"),
                "unassign" => await q.Where(x => x.LockedBy == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.AgentId, (int?)null).SetProperty(x => x.AssignedAt, (DateTime?)null).SetProperty(x => x.UpdatedAt, now)),
                "reset" => await q.Where(x => x.State != "dnc").ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "new").SetProperty(x => x.Attempts, 0).SetProperty(x => x.NextCallAt, (DateTime?)null)
                    .SetProperty(x => x.LastResult, (string?)null).SetProperty(x => x.LockedBy, (int?)null).SetProperty(x => x.UpdatedAt, now)),
                "delete" => await DeleteContacts(db, ids),
                _ => throw ApiError.Bad("Thao tác không hợp lệ"),
            };
            OpsLog.Agent("telesale.bulk", u, kv: new { action = b.Str("action"), n });
            return Results.Json(new { affected = n }, J.Opts);
        });

        // ============================================================ màn Gọi tiếp
        g.MapGet("/my", async (HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            await Housekeep(db);
            var now = Clock.Now;
            var endToday = Clock.VnMidnightUtc() + TimeSpan.FromDays(1);
            var since = Clock.VnMidnightUtc();
            var camps = (await db.TsCampaigns.AsNoTracking().Where(c => c.Status == "running").OrderByDescending(c => c.Id).ToListAsync())
                .Where(c => IsMember(u, c) || u.SeesAll()).ToList();
            var arr = new JsonArray();
            foreach (var c in camps)
            {
                var q = db.TsContacts.AsNoTracking().Where(x => x.CampaignId == c.Id);
                arr.Add(J.Node(new
                {
                    c.Id, c.Name, member = IsMember(u, c), window_error = WindowError(c), c.CallFrom, c.CallTo,
                    due = await q.CountAsync(x => x.AgentId == u.Id && (x.State == "callback" || x.State == "retry") && x.NextCallAt <= now),
                    callbacks_today = await q.CountAsync(x => x.AgentId == u.Id && x.State == "callback" && x.NextCallAt <= endToday),
                    mine_new = await q.CountAsync(x => x.AgentId == u.Id && x.State == "new"),
                    pool = await q.CountAsync(x => x.AgentId == null && x.State == "new"),
                }));
            }
            var att = await db.TsAttempts.AsNoTracking().Where(x => x.AgentId == u.Id && x.CreatedAt >= since).Select(x => new { x.Result, x.TalkSec }).ToListAsync();
            var talk = await db.Calls.AsNoTracking().Where(x => x.AgentId == u.Id && x.Direction == "out" && x.StartedAt >= since).SumAsync(x => (int?)x.TalkSec) ?? 0;
            var cur = await db.TsContacts.AsNoTracking().FirstOrDefaultAsync(x => x.LockedBy == u.Id);
            var names = await db.UserNames();
            return Results.Json(new
            {
                campaigns = arr,
                today = new
                {
                    attempts = att.Count, connected = att.Count(x => !NotConnected.Contains(x.Result)), won = att.Count(x => x.Result == "won"),
                    interested = att.Count(x => x.Result == "interested"), callbacks = att.Count(x => x.Result == "callback"), talk_sec = talk,
                    overdue = await db.TsContacts.AsNoTracking().CountAsync(x => x.AgentId == u.Id && x.State == "callback" && x.NextCallAt < now - TimeSpan.FromMinutes(15)),
                },
                current = cur is null ? null : await ContactOut(db, cur, names, true),
                outcomes = Outcomes.Select(o => new { code = o.Code, label = o.Label, kind = o.Kind }),
            }, J.Opts);
        });

        // danh sách cần gọi của tôi trong chiến dịch (cột trái màn Gọi tiếp)
        g.MapGet("/queue", async (HttpContext ctx, AppDb db, int campaign_id) =>
        {
            var u = await ctx.CurrentUser(db);
            var now = Clock.Now;
            var endToday = Clock.VnMidnightUtc() + TimeSpan.FromDays(1);
            var q = db.TsContacts.AsNoTracking().Where(x => x.CampaignId == campaign_id);
            var due = await q.Where(x => x.AgentId == u.Id && (x.State == "callback" || x.State == "retry") && x.NextCallAt <= endToday).OrderBy(x => x.NextCallAt).Take(100).ToListAsync();
            var fresh = await q.Where(x => (x.AgentId == u.Id || x.AgentId == null) && x.State == "new").OrderBy(x => x.AgentId == null).ThenBy(x => x.Id).Take(50).ToListAsync();
            var later = await q.Where(x => x.AgentId == u.Id && (x.State == "callback" || x.State == "retry") && x.NextCallAt > endToday).OrderBy(x => x.NextCallAt).Take(50).ToListAsync();
            var names = await db.UserNames();
            async Task<JsonArray> A(List<TsContact> l) { var a = new JsonArray(); foreach (var x in l) a.Add(await ContactOut(db, x, names)); return a; }
            return Results.Json(new
            {
                due = await A(due), fresh = await A(fresh), later = await A(later),
                counts = new
                {
                    due = await q.CountAsync(x => x.AgentId == u.Id && (x.State == "callback" || x.State == "retry") && x.NextCallAt <= endToday),
                    fresh = await q.CountAsync(x => (x.AgentId == u.Id || x.AgentId == null) && x.State == "new"),
                    later = await q.CountAsync(x => x.AgentId == u.Id && (x.State == "callback" || x.State == "retry") && x.NextCallAt > endToday),
                },
            }, J.Opts);
        });

        // lấy số kế tiếp
        g.MapPost("/next", async (JsonObject b, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            var camp = await Camp(db, b.Int("campaign_id") ?? 0);
            if (!IsMember(u, camp) && !u.SeesAll()) throw ApiError.Forbidden("Bạn không thuộc chiến dịch này");
            if (WindowError(camp) is { } err) throw ApiError.Bad(err);
            var names = await db.UserNames();
            var cur = await db.TsContacts.FirstOrDefaultAsync(x => x.LockedBy == u.Id && x.CampaignId == camp.Id);
            if (cur is not null) return Results.Json(new { contact = await ContactOut(db, cur, names, true) }, J.Opts);
            await ReleaseMyLocks(db, u.Id);
            var next = await PickNext(db, u, camp);
            if (next is null)
            {
                var upcoming = await db.TsContacts.AsNoTracking().Where(x => x.CampaignId == camp.Id && x.AgentId == u.Id && (x.State == "callback" || x.State == "retry") && x.NextCallAt != null)
                    .OrderBy(x => x.NextCallAt).Select(x => x.NextCallAt).FirstOrDefaultAsync();
                var cap = camp.DailyCap > 0 && await db.TsContacts.CountAsync(x => x.CampaignId == camp.Id && x.AgentId == u.Id && x.AssignedAt >= Clock.VnMidnightUtc()) >= camp.DailyCap;
                return Results.Json(new
                {
                    contact = (object?)null,
                    message = cap ? $"Bạn đã nhận đủ {camp.DailyCap} data mới hôm nay — chỉ còn các cuộc gọi lại."
                        : "Hết số cần gọi lúc này" + (upcoming is { } t ? $" — cuộc gọi lại kế tiếp lúc {(t + Clock.Vn):HH:mm dd/MM}" : ""),
                }, J.Opts);
            }
            return Results.Json(new { contact = await ContactOut(db, next, names, true) }, J.Opts);
        });

        // mở một số cụ thể (từ danh sách / lịch gọi lại)
        g.MapPost("/contacts/{id:int}/open", async (int id, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            var c = await db.TsContacts.FirstOrDefaultAsync(x => x.Id == id) ?? throw ApiError.NotFound();
            var camp = await Camp(db, c.CampaignId);
            if (c.AgentId is int a && a != u.Id && !u.SeesAll()) throw ApiError.Forbidden("Số này đang do nhân viên khác phụ trách");
            if (!IsMember(u, camp) && !u.SeesAll()) throw ApiError.Forbidden("Bạn không thuộc chiến dịch này");
            if (c.State is "done" or "dnc" && !u.SeesAll()) throw ApiError.Bad("Số này đã kết thúc trong chiến dịch");
            var now = Clock.Now;
            if (c.LockedBy is int lb && lb != u.Id && c.LockedAt > now - LockStale) throw ApiError.Bad($"{(await db.UserNames()).Get(lb) ?? "Nhân viên khác"} đang mở số này");
            await ReleaseMyLocks(db, u.Id, id);
            c.LockedBy = u.Id; c.LockedAt = now; c.AgentId ??= u.Id; c.AssignedAt ??= now;
            await db.SaveChangesAsync();
            return Results.Json(new { contact = await ContactOut(db, c, await db.UserNames(), true) }, J.Opts);
        });

        g.MapPost("/contacts/{id:int}/skip", async (int id, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            var c = await db.TsContacts.FirstOrDefaultAsync(x => x.Id == id && x.LockedBy == u.Id) ?? throw ApiError.NotFound();
            c.LockedBy = null; c.LockedAt = null; c.UpdatedAt = Clock.Now;
            if (c.State == "new") c.NextCallAt = Clock.Now + TimeSpan.FromMinutes(30);
            await db.SaveChangesAsync();
            return Results.Json(new { ok = true }, J.Opts);
        });

        // lưu kết quả cuộc gọi
        g.MapPost("/contacts/{id:int}/result", async (int id, JsonObject b, HttpContext ctx, AppDb db, Poke poke) =>
        {
            var u = await ctx.CurrentUser(db);
            var c = await db.TsContacts.FirstOrDefaultAsync(x => x.Id == id) ?? throw ApiError.NotFound();
            if (c.LockedBy != u.Id && c.AgentId != u.Id && !u.SeesAll()) throw ApiError.Forbidden("Số này không do bạn phụ trách");
            var camp = await Camp(db, c.CampaignId);
            var code = b.Str("result") ?? "";
            var kind = Kind(code);
            if (kind == "") throw new ApiError(422, "result: Chọn kết quả cuộc gọi");
            var note = b.Str("note")?.Trim().Trunc(1000).NullIfEmpty();
            var now = Clock.Now;
            DateTime? cb = null;
            if (b.Str("callback_at").NullIfEmpty() is { } cbs)
            {
                cb = ParseLocal(cbs) ?? throw new ApiError(422, "callback_at: Thời gian hẹn không hợp lệ");
                if (cb < now - TimeSpan.FromMinutes(1)) throw new ApiError(422, "callback_at: Thời gian hẹn đã qua");
            }
            if (kind == "callback" && cb is null) throw new ApiError(422, "callback_at: Chọn thời gian hẹn gọi lại");

            // nối với cuộc gọi vừa thực hiện trên tổng đài (cùng số, cùng nhân viên)
            var from = (c.LockedAt ?? now) - TimeSpan.FromMinutes(2);
            var t2 = OmniCore.PhoneTail(c.Phone2);
            if (t2.Length < 6) t2 = c.PhoneTail;
            var call = c.PhoneTail.Length >= 6
                ? await db.Calls.AsNoTracking().Where(x => x.AgentId == u.Id && x.Phone != null && (x.Phone.EndsWith(c.PhoneTail) || x.Phone.EndsWith(t2)) && x.StartedAt >= from).OrderByDescending(x => x.StartedAt).FirstOrDefaultAsync()
                : null;
            // một giao dịch: lần gọi + cập nhật số + khách tiềm năng + hoạt động + bảng tổng hợp
            await using var tx = await db.Database.BeginTransactionAsync();
            decimal? amount = null;
            if (b.Str("amount").NullIfEmpty() is { } am)
            {
                var digits = new string(am.Where(ch => char.IsDigit(ch) || ch == '.').ToArray());
                if (!decimal.TryParse(digits.Replace(".", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var a) || a < 0 || a > 1_000_000_000_000m)
                    throw new ApiError(422, "amount: Giá trị không hợp lệ");
                amount = a;
            }
            var vn = now + Clock.Vn;
            var att = new TsAttempt
            {
                CampaignId = c.CampaignId, ContactId = c.Id, AgentId = u.Id, CallId = call?.Id, Result = code, Note = note, CallbackAt = cb, TalkSec = call?.TalkSec ?? 0,
                AttemptNo = c.Attempts + 1, Connected = !NotConnected.Contains(code), Amount = code == "won" ? amount : null,
                Product = code == "won" ? b.Str("product")?.Trim().Trunc(200).NullIfEmpty() : null,
                DayVn = DateOnly.FromDateTime(vn), HourVn = (short)vn.Hour, CreatedAt = now,
            };
            db.TsAttempts.Add(att);

            c.Attempts++;
            c.LastResult = code; c.LastCallAt = now; c.LockedBy = null; c.LockedAt = null; c.UpdatedAt = now;
            c.AgentId ??= u.Id;
            if (note is not null) c.Note = note;
            switch (kind)
            {
                case "retry":
                    var tries = await db.TsAttempts.CountAsync(x => x.ContactId == c.Id && (x.Result == "noanswer" || x.Result == "busy")) + 1;
                    if (cb is not null) { c.State = "callback"; c.NextCallAt = cb; }
                    else if (tries >= camp.MaxAttempts) { c.State = "done"; c.NextCallAt = null; }
                    else { c.State = "retry"; c.NextCallAt = now + TimeSpan.FromMinutes(camp.RetryMinutes); }
                    break;
                case "callback": c.State = "callback"; c.NextCallAt = cb; break;
                case "positive": c.State = cb is null ? "done" : "callback"; c.NextCallAt = cb; break;
                case "dnc":
                    c.State = "dnc"; c.NextCallAt = null;
                    if (!await db.TsDnc.AnyAsync(x => x.PhoneTail == c.PhoneTail))
                        db.TsDnc.Add(new TsDnc { Phone = c.Phone, PhoneTail = c.PhoneTail, Reason = note ?? $"Khách yêu cầu (chiến dịch {camp.Name})".Trunc(200), CreatedBy = u.Id, CreatedAt = now });
                    break;
                default: c.State = "done"; c.NextCallAt = null; break;
            }

            // đồng bộ CRM: tạo khách tiềm năng khi khách quan tâm, cập nhật trạng thái, ghi hoạt động
            if (Positive.Contains(code) && c.CustomerId is null && c.LeadId is null)
            {
                var lead = new Lead
                {
                    Name = c.Name, Phone = c.Phone, Email = c.Email, Source = (c.Source ?? $"Telesale: {camp.Name}").Trunc(100),
                    Need = (b.Str("need")?.Trim()).NullIfEmpty() ?? note ?? c.Info, Status = "qualified", OwnerId = u.Id, CreatedAt = now,
                };
                db.Leads.Add(lead);
                await db.SaveChangesAsync();
                c.LeadId = lead.Id;
            }
            else if (c.LeadId is int lid && c.CustomerId is null && await db.Leads.FirstOrDefaultAsync(x => x.Id == lid) is { } ld)
            {
                if (Positive.Contains(code) && ld.Status is "new" or "contacted") ld.Status = "qualified";
                else if (code is "rejected" or "dnc" && ld.Status is "new" or "contacted") ld.Status = "lost";
                else if (!NotConnected.Contains(code) && ld.Status == "new") ld.Status = "contacted";
                if (b.Str("need")?.Trim().NullIfEmpty() is { } need) ld.Need = need;
                ld.OwnerId ??= u.Id;
            }
            if (c.CustomerId is not null || c.LeadId is not null)
            {
                var txt = $"Telesale «{camp.Name}»: {Label(code)}" + (cb is { } t ? $" · hẹn gọi lại {(t + Clock.Vn):HH:mm dd/MM}" : "") + (note is not null ? $" — {note}" : "");
                db.Activities.Add(new Activity
                {
                    Kind = "call", Content = txt.Trunc(2000), RelatedType = c.CustomerId is not null ? "customer" : "lead",
                    RelatedId = c.CustomerId ?? c.LeadId!.Value, UserId = u.Id, CreatedAt = now,
                });
            }
            await db.SaveChangesAsync();
            await Tally(db, att);
            await tx.CommitAsync();
            OpsLog.Agent("telesale.result", u, kv: new { campaign = camp.Id, contact = c.Id, result = code, state = c.State, call = call?.Id });
            poke.Send("data");
            return Results.Json(new { contact = await ContactOut(db, c, await db.UserNames()), call_id = call?.Id }, J.Opts);
        });

        // ============================================================ lịch gọi lại
        g.MapGet("/callbacks", async (HttpContext ctx, AppDb db, string? when, int? agent_id, int? campaign_id, string? scope) =>
        {
            var u = await ctx.CurrentUser(db);
            var now = Clock.Now;
            var start = Clock.VnMidnightUtc();
            var end = start + TimeSpan.FromDays(1);
            var q = db.TsContacts.AsNoTracking().Where(x => x.State == "callback" || x.State == "retry");
            if (!u.SeesAll() || scope != "all") q = q.Where(x => x.AgentId == u.Id);
            else if (agent_id is int a) q = q.Where(x => x.AgentId == a);
            if (campaign_id is int ci) q = q.Where(x => x.CampaignId == ci);
            var counts = new
            {
                overdue = await q.CountAsync(x => x.State == "callback" && x.NextCallAt < now),
                today = await q.CountAsync(x => x.State == "callback" && x.NextCallAt >= start && x.NextCallAt < end),
                upcoming = await q.CountAsync(x => x.State == "callback" && x.NextCallAt >= end),
                retry = await q.CountAsync(x => x.State == "retry"),
            };
            q = when switch
            {
                "overdue" => q.Where(x => x.State == "callback" && x.NextCallAt < now),
                "upcoming" => q.Where(x => x.State == "callback" && x.NextCallAt >= end),
                "retry" => q.Where(x => x.State == "retry"),
                "all" => q,
                _ => q.Where(x => x.State == "callback" && x.NextCallAt >= start && x.NextCallAt < end),
            };
            var items = await q.OrderBy(x => x.NextCallAt).Take(500).ToListAsync();
            var names = await db.UserNames();
            var camps = await db.TsCampaigns.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name);
            var arr = new JsonArray();
            foreach (var x in items)
            {
                var d = await ContactOut(db, x, names);
                d["campaign_name"] = camps.GetValueOrDefault(x.CampaignId);
                d["overdue"] = x.NextCallAt < now;
                arr.Add(d);
            }
            return Results.Json(new { items = arr, counts }, J.Opts);
        });

        g.MapPatch("/contacts/{id:int}", async (int id, JsonObject b, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            var c = await db.TsContacts.FirstOrDefaultAsync(x => x.Id == id) ?? throw ApiError.NotFound();
            if (c.AgentId != u.Id && !u.SeesAll()) throw ApiError.Forbidden();
            if (b.Has("next_call_at"))
            {
                var t = ParseLocal(b.Str("next_call_at")) ?? throw new ApiError(422, "next_call_at: Thời gian không hợp lệ");
                c.NextCallAt = t;
                if (c.State is "new" or "retry") c.State = "callback";
            }
            if (b.Has("note")) c.Note = b.Str("note")?.Trim().Trunc(1000).NullIfEmpty();
            if (b.Has("name")) c.Name = V.Req(b.Str("name")?.Trim(), "name", 1, 200);
            if (b.Has("agent_id") && u.SeesAll()) { c.AgentId = b.Int("agent_id"); c.AssignedAt = c.AgentId is null ? null : Clock.Now; }
            c.UpdatedAt = Clock.Now;
            await db.SaveChangesAsync();
            return Results.Json(await ContactOut(db, c, await db.UserNames()), J.Opts);
        });

        // ============================================================ danh sách không gọi
        g.MapGet("/dnc", async (HttpContext ctx, AppDb db, string? q, int? page) =>
        {
            var u = await ctx.CurrentUser(db);
            var query = db.TsDnc.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(q)) { var t = OmniCore.PhoneTail(q); query = query.Where(x => x.Phone.Contains(t)); }
            var total = await query.CountAsync();
            var pg = Math.Max(page ?? 1, 1);
            var items = await query.OrderByDescending(x => x.Id).Skip((pg - 1) * 100).Take(100).ToListAsync();
            var names = await db.UserNames();
            return Results.Json(new { items = items.Select(x => J.Merge(x, new { created_by_name = names.Get(x.CreatedBy) })), total, page = pg }, J.Opts);
        });

        g.MapPost("/dnc", async (JsonObject b, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            u.RequireLead();
            var reason = b.Str("reason")?.Trim().Trunc(200).NullIfEmpty();
            var have = (await db.TsDnc.AsNoTracking().Select(x => x.PhoneTail).ToListAsync()).ToHashSet();
            int added = 0, invalid = 0;
            foreach (var raw in (b.Str("phones") ?? "").Split(['\n', ',', ';', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var p = Norm(raw);
                var t = OmniCore.PhoneTail(p);
                if (p is null || t.Length < 8) { invalid++; continue; }
                if (!have.Add(t)) continue;
                db.TsDnc.Add(new TsDnc { Phone = p, PhoneTail = t, Reason = reason, CreatedBy = u.Id, CreatedAt = Clock.Now });
                added++;
            }
            await db.SaveChangesAsync();
            var tails = have.ToList();
            // các số đang chờ gọi trong mọi chiến dịch → chuyển sang "không gọi"
            var blocked = await db.TsContacts.Where(x => (x.State == "new" || x.State == "retry" || x.State == "callback") && tails.Contains(x.PhoneTail))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "dnc").SetProperty(x => x.UpdatedAt, Clock.Now));
            return Results.Json(new { added, invalid, blocked }, J.Opts);
        });

        g.MapDelete("/dnc/{id:int}", async (int id, HttpContext ctx, AppDb db) =>
        {
            var u = await ctx.CurrentUser(db);
            u.RequireLead();
            await db.TsDnc.Where(x => x.Id == id).ExecuteDeleteAsync();
            return Results.Json(new { ok = true }, J.Opts);
        });
    }

    /// <summary>Cộng một lần gọi vào bảng tổng hợp ngày (UPSERT một dòng — không khóa bảng, không quét).</summary>
    static Task Tally(AppDb db, TsAttempt a)
    {
        int R(string code) => a.Result == code ? 1 : 0;
        return db.Database.ExecuteSqlInterpolatedAsync($@"
INSERT INTO sales.daily_stats AS d (day, campaign_id, agent_id, attempts, connected, first_touch, noanswer, busy, wrong, callback, interested, won, rejected, dnc, talk_sec, amount, updated_at)
VALUES ({a.DayVn}, {a.CampaignId}, {a.AgentId ?? 0}, 1, {(a.Connected ? 1 : 0)}, {(a.AttemptNo == 1 ? 1 : 0)}, {R("noanswer")}, {R("busy")}, {R("wrong")}, {R("callback")}, {R("interested")}, {R("won")}, {R("rejected")}, {R("dnc")}, {(long)a.TalkSec}, {a.Amount ?? 0m}, now() AT TIME ZONE 'UTC')
ON CONFLICT (day, campaign_id, agent_id) DO UPDATE SET
  attempts = d.attempts + 1, connected = d.connected + EXCLUDED.connected, first_touch = d.first_touch + EXCLUDED.first_touch,
  noanswer = d.noanswer + EXCLUDED.noanswer, busy = d.busy + EXCLUDED.busy, wrong = d.wrong + EXCLUDED.wrong, callback = d.callback + EXCLUDED.callback,
  interested = d.interested + EXCLUDED.interested, won = d.won + EXCLUDED.won, rejected = d.rejected + EXCLUDED.rejected, dnc = d.dnc + EXCLUDED.dnc,
  talk_sec = d.talk_sec + EXCLUDED.talk_sec, amount = d.amount + EXCLUDED.amount, updated_at = EXCLUDED.updated_at");
    }

    static async Task<int> DeleteContacts(AppDb db, List<int> ids)
    {
        await db.TsAttempts.Where(x => ids.Contains(x.ContactId)).ExecuteDeleteAsync();
        return await db.TsContacts.Where(x => ids.Contains(x.Id)).ExecuteDeleteAsync();
    }
}
