using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Omini.Shared.Data;
using Omini.Shared.Domain;
using Omini.Shared.Files;
using Omini.Shared.Logging;
using Omini.Shared.Web;

namespace Omini.Conversations;

/// <summary>Tệp đính kèm khách gửi đến (chưa lưu). Ready = tệp đã lưu sẵn trên máy chủ (files.att).</summary>
public record InAtt(string? Type, string? Url, string? Name = null, string? Mime = null, string? MediaId = null, byte[]? Data = null,
    Dictionary<string, object?>? Ready = null);

/// <summary>Nhận tin vào (webhook / email / chat website) — channels.ingest và các bộ phân tích payload.</summary>
public partial class OmniCore
{
    /// <summary>Nhân viên kinh doanh đang có ít khách tiềm năng mở nhất.</summary>
    public async Task<int?> PickOwner()
    {
        var sales = await db.Users.Where(u => u.Active && u.Role == "sales").ToListAsync();
        if (sales.Count == 0) return null;
        var counts = await db.Leads.Where(l => l.Status == "new" || l.Status == "contacted").GroupBy(l => l.OwnerId)
            .Select(g => new { g.Key, N = g.Count() }).ToListAsync();
        int Cnt(int id) => counts.FirstOrDefault(c => c.Key == id)?.N ?? 0;
        return sales.OrderBy(u => Cnt(u.Id)).First().Id; // ổn định theo thứ tự id như min() của Python
    }

    /// <summary>Lưu bản sao mọi tệp khách gửi trên máy chủ (đường dẫn của nền tảng sẽ hết hạn).</summary>
    async Task<JsonArray> Localize(string channel, List<InAtt> atts, int convId)
    {
        var outp = new JsonArray();
        foreach (var a in atts)
        {
            if (a.Ready is not null) { outp.Add(J.Obj(a.Ready)); continue; }
            Upload? up = null;
            try
            {
                if (a.Data is { Length: > 0 })
                    up = await FileStore.Save(db, a.Data, a.Name, a.Mime, "customer", conversationId: convId, folder: FileStore.Folder("customer", channel));
                else if (a.MediaId is not null && channel == "whatsapp")
                {
                    var (_, tok) = await Wa();
                    var (st, info, _) = await Call("whatsapp", HttpMethod.Get, $"{FbGraph}/{a.MediaId}", null, new() { ["Authorization"] = $"Bearer {tok}" });
                    WaCheck(st, info);
                    if (S(info["url"]) is { Length: > 0 } u)
                        up = await FileStore.FetchRemote(db, Http, log, u, a.Name, new() { ["Authorization"] = $"Bearer {tok}" }, convId, a.Type, FileStore.Folder("customer", channel));
                }
                else if ((a.Url ?? "").StartsWith("http") && a.Type is not ("sticker" or "location" or "fallback" or "link"))
                    up = await FileStore.FetchRemote(db, Http, log, a.Url!, a.Name, null, convId, a.Type, FileStore.Folder("customer", channel));
            }
            catch (Exception e) { log.LogWarning("attachment {Channel}: {Err}", channel, e.Message); } // không bao giờ mất tin vì tệp
            if (up is not null)
            {
                var d = FileStore.Att(up);
                if (a.Type is "sticker" or "gif") d["type"] = a.Type;
                d["origin_url"] = a.Url;
                outp.Add(J.Obj(d));
            }
            else
            {
                var d = new JsonObject { ["type"] = a.Type, ["url"] = a.Url };
                if (a.Name is not null) d["name"] = a.Name;
                if (a.Mime is not null) d["mime"] = a.Mime;
                outp.Add(d);
            }
        }
        return outp;
    }

    /// <summary>Gắn hội thoại với khách hàng / khách tiềm năng có cùng số điện thoại hoặc email.</summary>
    public async Task LinkCustomer(Conversation conv, string? contact)
    {
        if (string.IsNullOrEmpty(contact) || conv.CustomerId is not null) return;
        var low = contact.ToLower();
        var isMail = contact.Contains('@');
        var cu = isMail ? await db.Customers.FirstOrDefaultAsync(c => c.Email != null && c.Email.ToLower() == low)
                        : await db.Customers.FirstOrDefaultAsync(c => c.Phone != null && c.Phone.ToLower() == low);
        if (cu is not null)
        {
            conv.CustomerId = cu.Id;
            conv.Vip = conv.Vip || cu.Vip;
        }
        if (conv.LeadId is null)
        {
            var q = isMail ? db.Leads.Where(l => l.Email != null && l.Email.ToLower() == low) : db.Leads.Where(l => l.Phone != null && l.Phone.ToLower() == low);
            if (await q.OrderByDescending(l => l.Id).FirstOrDefaultAsync() is { } ld) conv.LeadId = ld.Id;
        }
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> ProfileAt = new();
    static readonly HashSet<string> ProfileTok = []; // chữ ký token đang dùng, theo kênh 
    static string Placeholder(string channel, string extId) => $"Khách {Labels.Of(channel).ToLower()} #{(extId.Length > 4 ? extId[^4..] : extId)}";

    /// <summary>Lấy lại tên / ảnh đại diện Messenger, Zalo khi lần trước chưa lấy được (thiếu quyền, lỗi mạng),
    /// và làm mới ảnh mỗi ngày (link ảnh Facebook hết hạn sau vài ngày). Tên do nhân viên tự sửa thì giữ nguyên.</summary>
    /// <param name="force">Nhân viên bấm "Lấy tên & ảnh": bỏ qua giới hạn thời gian, ghi đè cả tên; lỗi ném ra để báo lên giao diện.</param>
    /// <returns>null = bỏ qua (chưa đến lúc thử lại), true = đã tra được, false = tra lỗi.</returns>
    public async Task<bool?> RefreshProfile(Conversation conv, bool force = false)
    {
        if (conv.Channel is not ("messenger" or "zalo"))
        {
            if (force) throw new ChannelError("Chỉ lấy được hồ sơ khách của Messenger và Zalo");
            return null;
        }
        // Đổi token (vd. vừa thay mã Trang đủ quyền) → bỏ bộ đếm thời gian, thử lại ngay cho mọi khách.
        if (conv.Channel == "messenger") await UsePage(conv.PageId);
        var tok = conv.Channel == "zalo" ? (await Settings()).Get("zalo_access_token") ?? "" : (await CurPage())?.Token ?? "";
        var sig = $"{conv.Channel}:{tok.GetHashCode()}";
        lock (ProfileTok)
            if (!ProfileTok.Contains(sig))
            {
                foreach (var k in ProfileAt.Keys.Where(k => k.StartsWith(conv.Channel + ":")).ToList()) ProfileAt.TryRemove(k, out _);
                ProfileTok.RemoveWhere(x => x.StartsWith(conv.Channel + ":")); ProfileTok.Add(sig);
            }
        var placeholder = string.IsNullOrEmpty(conv.Name) || conv.Name == Placeholder(conv.Channel, conv.ExternalUserId);
        var key = $"{conv.Channel}:{conv.ExternalUserId}";
        var wait = placeholder ? TimeSpan.FromMinutes(5) : string.IsNullOrEmpty(conv.Avatar) ? TimeSpan.FromHours(6) : TimeSpan.FromHours(24);
        if (!force && ProfileAt.TryGetValue(key, out var at) && Clock.Now - at < wait) return null;
        ProfileAt[key] = Clock.Now;
        if (ProfileAt.Count > 20000) ProfileAt.Clear();
        (string? Name, string? Avatar) p;
        try { p = conv.Channel == "zalo" ? await ZaloProfile(conv.ExternalUserId) : await MessengerProfile(conv.ExternalUserId); }
        catch (Exception e)
        {
            log.LogWarning("profile lookup failed: {Err}", e.Message);
            if (force) throw e as ChannelError ?? new ChannelError(e.Message);
            return false;
        }
        if (force && string.IsNullOrEmpty(p.Name) && string.IsNullOrEmpty(p.Avatar))
            throw new ChannelError("Nền tảng không trả về tên / ảnh của khách này");
        if (!string.IsNullOrEmpty(p.Avatar)) conv.Avatar = p.Avatar.Trunc(600);
        if ((placeholder || force) && !string.IsNullOrEmpty(p.Name))
        {
            var old = conv.Name;
            conv.Name = p.Name.Trunc(200);
            if (conv.LeadId is int lid && await db.Leads.FindAsync(lid) is { } ld && ld.Name == old) ld.Name = conv.Name;
            if (conv.CustomerId is int cid && await db.Customers.FindAsync(cid) is { } cu && cu.Name == old) cu.Name = conv.Name;
        }
        return true;
    }

    /// <summary>Chạy nền: tự lấy tên / ảnh cho các hội thoại Messenger, Zalo còn tên tạm hoặc chưa có ảnh
    /// (ví dụ tạo lúc token còn thiếu quyền). Gặp lỗi ở một kênh thì dừng kênh đó (thường cùng một nguyên nhân).</summary>
    public async Task<int> SweepProfiles(int max = 25)
    {
        var cfg = await Settings();
        var since = Clock.Now.AddDays(-30);
        var n = 0;
        foreach (var ch in new[] { "messenger", "zalo" })
        {
            if (ch == "zalo" ? string.IsNullOrEmpty(cfg.Get("zalo_access_token")) : (await Pages(true)).Count == 0) continue;
            var prefix = $"Khách {Labels.Of(ch).ToLower()} #";
            var list = await db.Conversations.Where(c => c.Channel == ch && c.LastMessageAt >= since
                    && (c.Name == null || c.Name.StartsWith(prefix) || c.Avatar == null || c.Avatar == ""))
                .OrderByDescending(c => c.LastMessageAt).Take(max).ToListAsync();
            foreach (var c in list)
            {
                var r = await RefreshProfile(c);
                if (r == false) break;
                if (r == true) n++;
            }
        }
        if (n > 0) { await db.SaveChangesAsync(); poke.Send("conv"); }
        return n;
    }

    /// <summary>Lưu một tin (vào hoặc ra) của kênh. Trả về null nếu trùng (nền tảng gửi lại / tin của chính mình).</summary>
    public async Task<Message?> Ingest(string channel, string userExtId, string? text, List<InAtt> attachments, string? extMsgId, long? tsMs,
        string direction = "in", string? name = null, string? contact = null, string? subject = null, string? avatar = null, string? pageId = null)
    {
        if (extMsgId is not null && await db.Messages.AnyAsync(m => m.ExternalId == extMsgId)) return null;
        var conv = await db.Conversations.FirstOrDefaultAsync(c => c.Channel == channel && c.ExternalUserId == userExtId);
        var when = tsMs is long ms && ms > 0 ? Clock.FromUnixMs(ms) : Clock.Now;
        var isNew = conv is null;
        if (conv is null)
        {
            (string? Name, string? Avatar) profile = (null, null);
            try
            {
                ProfileAt[$"{channel}:{userExtId}"] = Clock.Now;
                if (channel == "zalo") profile = await ZaloProfile(userExtId);
                else if (channel == "messenger") profile = await MessengerProfile(userExtId);
            }
            catch (Exception e) { log.LogWarning("profile lookup failed: {Err}", e.Message); } // hồ sơ chỉ là best-effort
            conv = new Conversation
            {
                Channel = channel, ExternalUserId = userExtId, Status = "open", Priority = 1, CreatedAt = Clock.Now, LastMessageAt = Clock.Now,
                Name = (profile.Name ?? name ?? Placeholder(channel, userExtId)).Trunc(200),
                Avatar = profile.Avatar ?? avatar, Subject = subject, Contact = contact, PageId = channel == "messenger" ? pageId ?? await PageId() : null,
            };
            db.Conversations.Add(conv);
            await db.SaveChangesAsync();
        }
        else
        {
            if (channel == "messenger" && conv.PageId is null) conv.PageId = pageId ?? await PageId();
            if (direction == "in") await RefreshProfile(conv);
            if (!string.IsNullOrEmpty(contact) && string.IsNullOrEmpty(conv.Contact)) conv.Contact = contact;
            if (!string.IsNullOrEmpty(subject) && string.IsNullOrEmpty(conv.Subject)) conv.Subject = subject;
        }
        await LinkCustomer(conv, contact);
        var atts = attachments.Count > 0 ? await Localize(channel, attachments, conv.Id) : [];
        foreach (var a in atts)
            if (a?["upload_id"] is { } uid && await db.Uploads.FindAsync((int)uid.GetValue<double>()) is { ConversationId: null } up)
                up.ConversationId = conv.Id;
        var msg = new Message
        {
            ConversationId = conv.Id, Direction = direction, Text = text, ExternalId = extMsgId, CreatedAt = when,
            Attachments = atts.Count > 0 ? atts.ToJsonString(J.Opts) : null,
        };
        db.Messages.Add(msg);
        conv.LastText = Dicts.Preview(text, atts);
        conv.LastMessageAt = when;
        string? autoReply = null;
        if (direction == "in" && conv.Status == "closed" && atts.Count == 0)
            if (await SurveyReply(conv, msg, text)) // "5" sau khảo sát: ghi điểm, giữ case đã đóng
            {
                await db.SaveChangesAsync();
                poke.Send("msg");
                return msg;
            }
        if (direction == "in")
        {
            conv.Unread += 1;
            await db.SaveChangesAsync();
            autoReply = await OnInbound(conv, text, when, isNew);
            var sess = await SessionOnMessage(conv, "in");
            msg.SessionId = sess.Id;
            OpsLog.Event("msg.in", conv, sess, kv: new
            {
                ext_msg = extMsgId, new_conv = isNew, owner = conv.OwnerId, attachments = atts.Count > 0 ? atts.Count : (int?)null,
                len = (text ?? "").Length, text = OpsLog.TextField(text),
            });
            if (isNew && conv.LeadId is null && conv.CustomerId is null && ((await Settings(true)).Get("auto_create_lead") ?? "1") == "1")
            {
                var lead = new Lead
                {
                    Name = conv.Name ?? "", Source = Labels.Of(channel), Need = text, OwnerId = conv.OwnerId, CreatedAt = Clock.Now,
                    Phone = contact is not null && !contact.Contains('@') ? contact : null,
                    Email = contact is not null && contact.Contains('@') ? contact : null,
                };
                db.Leads.Add(lead);
                await db.SaveChangesAsync();
                conv.LeadId = lead.Id;
                db.Activities.Add(new Activity { Kind = "system", RelatedType = "lead", RelatedId = lead.Id, Content = $"Tự động tạo từ tương tác {Labels.Of(channel)}", CreatedAt = Clock.Now });
            }
        }
        else
        {   // gửi từ ngoài CRM (vd. hộp thư Trang): khách đã được trả lời
            conv.WaitingSince = null; conv.SlaDueAt = null;
            await db.SaveChangesAsync();
            var sess = await SessionOnMessage(conv, "out");
            msg.SessionId = sess.Id;
            OpsLog.Event("msg.out", conv, sess, kv: new { source = "external", ext_msg = extMsgId, len = (text ?? "").Length, text = OpsLog.TextField(text) });
        }
        await db.SaveChangesAsync();
        if (autoReply is not null && channel != "call") // cuộc gọi: không tự nhắn ngoài giờ
        {
            var o = new Message { ConversationId = conv.Id, Direction = "out", Text = autoReply, SessionId = conv.SessionId, CreatedAt = Clock.Now };
            try { o.ExternalId = await Send(conv, autoReply); }
            catch (Exception e) { o.Status = "failed"; o.Error = e.Message.Trunc(500); }
            db.Messages.Add(o);
            OpsLog.Event("msg.auto", conv, await CurrentSession(conv), level: o.Status == "failed" ? LogLevel.Error : LogLevel.Information,
                kv: new { kind = "after_hours", status = o.Status, error = o.Error });
            await db.SaveChangesAsync();
        }
        poke.Send("msg");
        return msg;
    }

    // ---------------------------------------------------------------- phân tích payload webhook
    static JsonArray Arr(JsonNode? n) => n as JsonArray ?? [];
    static long? Long(JsonNode? n)
    {
        if (n is null) return null;
        return n.GetValueKind() switch
        {
            JsonValueKind.Number => (long)n.GetValue<double>(),
            JsonValueKind.String => long.TryParse(n.GetValue<string>(), out var l) ? l : null,
            _ => null,
        };
    }

    public async Task HandleMessenger(JsonObject body)
    {
        foreach (var entry in Arr(body["entry"]).OfType<JsonObject>())
        {
            var pid = S(entry["id"]);
            if (!string.IsNullOrEmpty(pid) && await db.FbPages.AnyAsync(x => x.PageId == pid)) await UsePage(pid); else { _page = null; pid = null; }
            if (Arr(entry["changes"]).Count > 0) await HandleFeed(entry);
            foreach (var ev in Arr(entry["messaging"]).OfType<JsonObject>())
            {
                if (ev["reaction"] is JsonObject rx && S(rx["mid"]) is { Length: > 0 } rmid)
                {   // khách thả / gỡ cảm xúc vào một tin nhắn
                    if (await db.Messages.FirstOrDefaultAsync(x => x.ExternalId == rmid) is { } rm)
                    {
                        rm.Reactions = S(rx["action"]) == "unreact" ? null : J.Dumps(new { emoji = S(rx["emoji"]), reaction = S(rx["reaction"]) });
                        rm.ReactionAt = Clock.Now;
                        await db.SaveChangesAsync();
                        poke.Send("msg");
                    }
                    continue;
                }
                if (ev["message"] is not JsonObject m) continue;
                var atts = Arr(m["attachments"]).OfType<JsonObject>().Select(a => new InAtt(S(a["type"]), S(a["payload"]?["url"]))).ToList();
                if (m.Truthy("is_echo"))
                    await Ingest("messenger", S(ev["recipient"]?["id"])!, S(m["text"]), atts, S(m["mid"]), Long(ev["timestamp"]), "out", pageId: pid);
                else
                    await Ingest("messenger", S(ev["sender"]?["id"])!, S(m["text"]), atts, S(m["mid"]), Long(ev["timestamp"]), pageId: pid);
            }
        }
    }

    static readonly HashSet<string> ZaloIn = ["user_send_text", "user_send_image", "user_send_file", "user_send_sticker", "user_send_gif",
        "user_send_link", "user_send_audio", "user_send_video", "user_send_location"];

    public async Task HandleZalo(JsonObject body)
    {
        var ev = S(body["event_name"]) ?? "";
        var m = body["message"] as JsonObject ?? [];
        var ts = Long(body["timestamp"]) is long t && t != 0 ? t : (long?)null;
        var atts = Arr(m["attachments"]).OfType<JsonObject>().Select(a =>
        {
            var p = a["payload"] as JsonObject ?? [];
            return new InAtt(S(a["type"]), S(p["url"]).NullIfEmpty() ?? S(p["thumbnail"]), S(p["name"]));
        }).ToList();
        if (ZaloIn.Contains(ev))
            await Ingest("zalo", S(body["sender"]?["id"])!, S(m["text"]), atts, S(m["msg_id"]), ts);
        else if (ev.StartsWith("oa_send_"))
            await Ingest("zalo", S(body["recipient"]?["id"])!, S(m["text"]), atts, S(m["msg_id"]), ts, "out");
        else if (ev == "follow" && S(body["follower"]?["id"]) is { Length: > 0 } uid)
        {
            await Ingest("zalo", uid, null, [], null, ts);
            var conv = await db.Conversations.FirstAsync(c => c.Channel == "zalo" && c.ExternalUserId == uid);
            var last = await db.Messages.Where(x => x.ConversationId == conv.Id).OrderByDescending(x => x.Id).FirstAsync();
            last.Text = "[Đã quan tâm OA]";
            conv.LastText = last.Text;
            await db.SaveChangesAsync();
        }
    }

    public async Task HandleWhatsapp(JsonObject body)
    {
        foreach (var entry in Arr(body["entry"]).OfType<JsonObject>())
        foreach (var ch in Arr(entry["changes"]).OfType<JsonObject>())
        {
            var v = ch["value"] as JsonObject ?? [];
            var names = Arr(v["contacts"]).OfType<JsonObject>().Where(x => S(x["wa_id"]) is not null)
                .GroupBy(x => S(x["wa_id"])!).ToDictionary(g => g.Key, g => S(g.Last()["profile"]?["name"]));
            foreach (var m in Arr(v["messages"]).OfType<JsonObject>())
            {
                var typ = S(m["type"]);
                var text = typ == "text" ? S(m["text"]?["body"]) : null;
                var atts = new List<InAtt>();
                if (typ is "image" or "video" or "audio" or "document" or "sticker")
                {
                    var media = m[typ] as JsonObject ?? [];
                    text = S(media["caption"]);
                    atts.Add(new InAtt(typ == "document" ? "file" : typ, null, S(media["filename"]), S(media["mime_type"]), S(media["id"])));
                }
                else if (typ == "location")
                {
                    var loc = m["location"] as JsonObject ?? [];
                    text = $"[Vị trí] https://maps.google.com/?q={S(loc["latitude"])},{S(loc["longitude"])}";
                }
                else if (typ is "button" or "interactive")
                    text = S(m["button"]?["text"]) ?? (m["interactive"]?.ToJsonString(J.Opts) ?? "null");
                var frm = S(m["from"]) ?? "";
                var ts = Long(m["timestamp"]) is long t && t != 0 ? t * 1000 : (long?)null;
                await Ingest("whatsapp", frm, text, atts, S(m["id"]), ts, name: names.GetValueOrDefault(frm), contact: PhoneLocal(frm));
            }
        }
    }
}
