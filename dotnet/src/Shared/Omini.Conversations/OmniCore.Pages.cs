using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Omini.Shared.Data;
using Omini.Shared.Domain;
using Omini.Shared.Web;

namespace Omini.Conversations;

/// <summary>
/// Nhiều Page Facebook: mỗi Page có mã truy cập riêng trong social.fb_pages. Mọi lệnh gọi Graph / Messenger dùng "Page hiện tại"
/// của phiên làm việc (UsePage); không chọn thì dùng Page mặc định. Bài viết, bình luận, hội thoại, bài đăng và chiến dịch đều gắn page_id.
/// </summary>
public partial class OmniCore
{
    FbPageAcct? _page;
    static string? _legacySig;

    /// <summary>Page Facebook đang dùng cho các lệnh gọi tiếp theo (null nếu chưa kết nối Page nào).</summary>
    public async Task<FbPageAcct?> CurPage()
    {
        if (_page is not null) return _page;
        await EnsureLegacyPage();
        _page = await db.FbPages.AsNoTracking().Where(x => x.Active && x.Token != null).OrderByDescending(x => x.IsDefault).ThenBy(x => x.Id).FirstOrDefaultAsync();
        return _page;
    }

    /// <summary>Chọn Page cho các lệnh gọi tiếp theo. pageId null / rỗng = Page mặc định.</summary>
    public async Task<FbPageAcct?> UsePage(string? pageId)
    {
        _page = null;
        if (string.IsNullOrEmpty(pageId)) return await CurPage();
        await EnsureLegacyPage();
        _page = await db.FbPages.AsNoTracking().FirstOrDefaultAsync(x => x.PageId == pageId)
                ?? throw new ChannelError($"Page Facebook {pageId} chưa được kết nối (hoặc đã gỡ) — vào Cài đặt Fanpage để thêm lại");
        return _page;
    }

    /// <summary>Dùng mã của Page sở hữu bài viết (bình luận / video / cảm xúc của bài đó).</summary>
    public async Task UsePageOfPost(int postId)
    {
        var pid = await db.FbPosts.AsNoTracking().Where(x => x.Id == postId).Select(x => x.PageId).FirstOrDefaultAsync();
        await UsePage(pid);
    }

    public async Task<List<FbPageAcct>> Pages(bool onlyActive = false)
    {
        await EnsureLegacyPage();
        var q = db.FbPages.AsNoTracking();
        if (onlyActive) q = q.Where(x => x.Active && x.Token != null);
        return await q.OrderByDescending(x => x.IsDefault).ThenBy(x => x.Name).ToListAsync();
    }

    /// <summary>Mã Page cũ cấu hình ở Kênh kết nối (một Page) → tự thêm vào danh sách nhiều Page (một lần, và mỗi khi mã đó đổi).</summary>
    async Task EnsureLegacyPage()
    {
        var raw = (await Settings(true)).Get("fb_page_token");
        if (string.IsNullOrEmpty(raw)) return;
        var sig = raw.GetHashCode().ToString();
        if (_legacySig == sig && await db.FbPages.AnyAsync()) return;
        try
        {
            var tok = await LegacyFbToken(); // đổi mã người dùng → mã Trang nếu cần, và cập nhật fb_page_id
            var pid = (await Settings(true)).Get("fb_page_id");
            if (string.IsNullOrEmpty(pid)) return;
            var row = await db.FbPages.FirstOrDefaultAsync(x => x.PageId == pid);
            if (row is null)
            {
                row = new FbPageAcct { PageId = pid, Name = "Fanpage", Token = tok, IsDefault = !await db.FbPages.AnyAsync(x => x.IsDefault) };
                db.FbPages.Add(row);
            }
            else if (row.Token != tok) { row.Token = tok; row.CheckError = null; }
            await db.SaveChangesAsync();
            if (row.Name == "Fanpage")
            {
                try { var (_, me, _) = await Call("facebook", HttpMethod.Get, $"{FbGraph}/me?" + Qs(("fields", "id,name,category,picture.type(small){url}"), ("access_token", tok)));
                    if (S(me["name"]) is { Length: > 0 } nm) { row.Name = nm; row.Category = S(me["category"]); row.Picture = S(me["picture"]?["data"]?["url"]); await db.SaveChangesAsync(); } }
                catch (Exception) { /* tên sẽ cập nhật ở lần kiểm tra sau */ }
            }
            _legacySig = sig;
        }
        catch (ChannelError e) { log.LogWarning("legacy page token: {Err}", e.Message); }
        db.ChangeTracker.Clear();
    }

    // ---------------------------------------------------------------- thêm Page từ mã người dùng / mã Trang
    public sealed record PageCandidate(string PageId, string Name, string? Category, string? Picture, string Token);

    /// <summary>Từ một mã (mã người dùng dài hạn hoặc mã Trang) liệt kê các Page quản lý được kèm mã Trang của từng Page.</summary>
    public async Task<List<PageCandidate>> DiscoverPages(string raw)
    {
        raw = raw.Trim();
        if (raw.Length < 20) throw new ChannelError("Mã truy cập quá ngắn");
        var (_, me, _) = await Call("facebook", HttpMethod.Get, $"{FbGraph}/me?" + Qs(("fields", "id,name"), ("metadata", "1"), ("access_token", raw)));
        if (me["error"] is JsonObject er)
            throw new ChannelError($"Facebook: {S(er["message"]) ?? "mã không hợp lệ"}" + (er.Int("code") == 190 ? " — mã đã hết hạn hoặc bị thu hồi, hãy tạo mã mới" : ""));
        var list = new List<PageCandidate>();
        if (S(me["metadata"]?["type"]) == "page")
        {
            var (_, d, _) = await Call("facebook", HttpMethod.Get, $"{FbGraph}/me?" + Qs(("fields", "id,name,category,picture.type(small){url}"), ("access_token", raw)));
            list.Add(new(S(d["id"]) ?? S(me["id"])!, S(d["name"]) ?? "Page", S(d["category"]), S(d["picture"]?["data"]?["url"]), raw));
            return list;
        }
        string? next = $"{FbGraph}/me/accounts?" + Qs(("fields", "id,name,category,access_token,picture.type(small){url}"), ("limit", "100"), ("access_token", raw));
        for (var i = 0; i < 5 && next is not null; i++)
        {
            var (_, acc, _) = await Call("facebook", HttpMethod.Get, next);
            if (acc["error"] is JsonObject e2) throw new ChannelError($"Facebook: {S(e2["message"])}");
            foreach (var x in Arr(acc["data"]).OfType<JsonObject>().Where(x => !string.IsNullOrEmpty(S(x["access_token"]))))
                list.Add(new(S(x["id"])!, S(x["name"]) ?? "Page", S(x["category"]), S(x["picture"]?["data"]?["url"]), S(x["access_token"])!));
            next = S(acc["paging"]?["next"]);
        }
        if (list.Count == 0)
            throw new ChannelError($"Tài khoản {S(me["name"])} không quản lý Page nào (hoặc mã thiếu quyền pages_show_list) — hãy cấp quyền rồi tạo lại mã");
        return list;
    }

    /// <summary>Lưu (thêm mới hoặc cập nhật mã) các Page đã chọn. Page đầu tiên trở thành mặc định nếu chưa có.</summary>
    public async Task<List<FbPageAcct>> SavePages(IEnumerable<PageCandidate> pick, int? userId)
    {
        var res = new List<FbPageAcct>();
        foreach (var c in pick)
        {
            var row = await db.FbPages.FirstOrDefaultAsync(x => x.PageId == c.PageId);
            if (row is null) { row = new FbPageAcct { PageId = c.PageId, ConnectedBy = userId, IsDefault = !await db.FbPages.AnyAsync(x => x.IsDefault) }; db.FbPages.Add(row); }
            row.Name = c.Name; row.Category = c.Category; row.Picture = c.Picture; row.Token = c.Token; row.Active = true; row.CheckError = null; row.CheckedAt = Clock.Now;
            await db.SaveChangesAsync();
            res.Add(row);
            // đăng ký nhận webhook feed + messages cho Page (nếu ứng dụng được phép) — lỗi thì bỏ qua, vẫn đồng bộ bằng polling
            try
            {
                await Call("facebook", HttpMethod.Post, $"{FbGraph}/{c.PageId}/subscribed_apps?" + Qs(("subscribed_fields", "feed,messages,message_echoes,message_reactions"), ("access_token", c.Token)));
            }
            catch (Exception e) { log.LogWarning("subscribed_apps {Page}: {Err}", c.PageId, e.Message); }
        }
        return res;
    }

    /// <summary>Kiểm tra mã từng Page (còn hiệu lực?) và ghi lại lỗi để giao diện báo.</summary>
    public async Task CheckPages()
    {
        foreach (var p in await db.FbPages.Where(x => x.Active && x.Token != null).ToListAsync())
        {
            try
            {
                var (_, me, _) = await Call("facebook", HttpMethod.Get, $"{FbGraph}/me?" + Qs(("fields", "id,name,picture.type(small){url}"), ("access_token", p.Token!)));
                if (me["error"] is JsonObject er) p.CheckError = S(er["message"])?.Trunc(480);
                else { p.CheckError = null; if (S(me["name"]) is { Length: > 0 } nm) p.Name = nm; if (S(me["picture"]?["data"]?["url"]) is { Length: > 0 } pic) p.Picture = pic; }
            }
            catch (Exception e) { p.CheckError = e.Message.Trunc(480); }
            p.CheckedAt = Clock.Now;
        }
        await db.SaveChangesAsync();
    }

    // ---------------------------------------------------------------- Messenger: lấy tin mới bằng polling (bù khi webhook chưa bật / bị lỡ), 10 giây / lần
    static readonly ConcurrentDictionary<string, DateTime> MsgWater = new();
    static readonly SemaphoreSlim MsgPollLock = new(1, 1);
    static DateTime _lastMsgPoll = DateTime.MinValue, _msgBackoff = DateTime.MinValue;

    public async Task<int> PollMessenger(TimeSpan minGap)
    {
        var now = Clock.Now;
        if (now < _msgBackoff || now - _lastMsgPoll < minGap) return 0;
        var pages = await Pages(true);
        if (pages.Count == 0 || !await MsgPollLock.WaitAsync(0)) return 0;
        var added = 0;
        try
        {
            _lastMsgPoll = now;
            foreach (var pg in pages)
            {
                try
                {
                    await UsePage(pg.PageId);
                    added += await PollMessengerPage(pg);
                }
                catch (ChannelError e)
                {
                    if (System.Text.RegularExpressions.Regex.IsMatch(e.Message, @"\(#(4|17|32|613)\)|limit", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) _msgBackoff = Clock.Now.AddMinutes(5);
                    log.LogWarning("messenger.poll {Page}: {Err}", pg.Name, e.Message);
                }
            }
            _page = null;
            if (added > 0) { poke.Send("msg"); log.LogInformation("messenger.poll new_messages={N}", added); }
            return added;
        }
        finally { MsgPollLock.Release(); }
    }

    async Task<int> PollMessengerPage(FbPageAcct pg)
    {
        var since = MsgWater.GetOrAdd(pg.PageId, _ => Clock.Now.AddMinutes(-10));
        var res = await Graph(HttpMethod.Get, "me/conversations", new()
        {
            ["platform"] = "messenger", ["limit"] = "20",
            ["fields"] = "updated_time,participants,messages.limit(15){id,message,from,created_time,attachments{mime_type,name,image_data,file_url}}",
        });
        var newest = since; var n = 0;
        foreach (var cv in Arr(res["data"]).OfType<JsonObject>().OrderBy(x => ParseTime(x["updated_time"])))
        {
            var upd = ParseTime(cv["updated_time"]);
            if (upd <= since) continue;
            if (upd > newest) newest = upd;
            var who = Arr(cv["participants"]?["data"]).OfType<JsonObject>().FirstOrDefault(x => S(x["id"]) != pg.PageId);
            var psid = S(who?["id"]);
            if (string.IsNullOrEmpty(psid)) continue;
            foreach (var m in Arr(cv["messages"]?["data"]).OfType<JsonObject>().OrderBy(x => ParseTime(x["created_time"])))
            {
                var mid = S(m["id"]); var when = ParseTime(m["created_time"]);
                if (string.IsNullOrEmpty(mid) || when <= since.AddMinutes(-1) || await db.Messages.AnyAsync(x => x.ExternalId == mid)) continue;
                var isOut = S(m["from"]?["id"]) == pg.PageId;
                var text = S(m["message"]);
                // dự phòng: tin cùng nội dung, cùng chiều, trong ±1 phút đã có (mã tin của webhook và API có thể khác dạng) → bỏ qua
                var conv = await db.Conversations.AsNoTracking().FirstOrDefaultAsync(c => c.Channel == "messenger" && c.ExternalUserId == psid);
                var dir = isOut ? "out" : "in";
                if (conv is not null && await db.Messages.AnyAsync(x => x.ConversationId == conv.Id && x.Direction == dir && x.Text == text
                        && x.CreatedAt >= when.AddMinutes(-1) && x.CreatedAt <= when.AddMinutes(1))) continue;
                var atts = Arr(m["attachments"]?["data"]).OfType<JsonObject>().Select(a =>
                {
                    var img = S(a["image_data"]?["url"]); var file = S(a["file_url"]);
                    return img is not null ? new InAtt("image", img) : file is not null ? new InAtt((S(a["mime_type"]) ?? "").StartsWith("video") ? "video" : (S(a["mime_type"]) ?? "").StartsWith("audio") ? "audio" : "file", file) : null;
                }).Where(a => a is not null).Select(a => a!).ToList();
                if (string.IsNullOrEmpty(text) && atts.Count == 0) continue;
                var ms = new DateTimeOffset(DateTime.SpecifyKind(when, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
                if (await Ingest("messenger", psid, text, atts, mid, ms, dir, name: isOut ? null : S(m["from"]?["name"]), pageId: pg.PageId) is not null) n++;
            }
        }
        MsgWater[pg.PageId] = newest;
        return n;
    }
}
