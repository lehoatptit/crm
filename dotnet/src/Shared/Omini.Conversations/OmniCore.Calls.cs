using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Omini.Shared.Data;
using Omini.Shared.Domain;
using Omini.Shared.Logging;

namespace Omini.Conversations;

/// <summary>
/// Kênh gọi điện: mỗi cuộc gọi kết thúc được ghi thành một tin trong hội thoại kênh "call" (theo số điện thoại khách),
/// nên cuộc gọi cũng có case, phiếu hỗ trợ, báo cáo CSKH như các kênh chat. Cuộc gọi nhỡ vào hàng chờ để gọi lại.
/// </summary>
public partial class OmniCore
{
    /// <summary>9 chữ số cuối của số điện thoại — so khớp bất kể định dạng.</summary>
    public static string PhoneTail(string? phone)
    {
        var d = phone is null ? "" : new string(phone.Where(char.IsDigit).ToArray());
        return d.Length > 9 ? d[^9..] : d;
    }

    public async Task<(Customer? Customer, Lead? Lead, Conversation? Conv)> FindByPhone(string? phone)
    {
        var tail = PhoneTail(phone);
        if (tail.Length < 6) return (null, null, null);
        var cu = await db.Customers.Where(c => c.Phone != null && Regex.Replace(c.Phone, @"\D", "").EndsWith(tail)).OrderBy(c => c.Id).FirstOrDefaultAsync();
        var ld = await db.Leads.Where(l => l.Phone != null && Regex.Replace(l.Phone, @"\D", "").EndsWith(tail)).OrderByDescending(l => l.Id).FirstOrDefaultAsync();
        var conv = await db.Conversations.Where(c => c.Channel == "call" && c.ExternalUserId == phone).FirstOrDefaultAsync()
                   ?? await db.Conversations.Where(c => c.Contact != null && Regex.Replace(c.Contact, @"\D", "").EndsWith(tail))
                       .OrderByDescending(c => c.LastMessageAt).FirstOrDefaultAsync();
        return (cu, ld, conv);
    }

    static string Mmss(int sec) => sec >= 3600 ? $"{sec / 3600}:{sec / 60 % 60:D2}:{sec % 60:D2}" : $"{sec / 60:D2}:{sec % 60:D2}";

    public static readonly Dictionary<string, string> CallResults = new()
    {
        ["answered"] = "Đã nghe", ["missed"] = "Gọi nhỡ", ["noanswer"] = "Không nghe máy", ["busy"] = "Máy bận", ["failed"] = "Không liên lạc được",
    };

    public static string CallText(Call c, User? agent)
    {
        var who = agent?.Name ?? (c.Extension is not null ? $"máy lẻ {c.Extension}" : null);
        if (c.Direction == "in")
            return c.Result == "answered"
                ? $"📞 Cuộc gọi đến · {Mmss(c.TalkSec)}" + (who is not null ? $" · {who} nghe máy" : "")
                : $"📞 Cuộc gọi nhỡ · đổ chuông {c.RingSec} giây";
        return c.Result == "answered"
            ? $"📞 Gọi đi · {Mmss(c.TalkSec)}" + (who is not null ? $" · {who}" : "")
            : $"📞 Gọi đi không thành công · {CallResults.GetValueOrDefault(c.Result ?? "", "không nghe máy").ToLowerInvariant()}" + (who is not null ? $" · {who}" : "");
    }

    /// <summary>Ghi cuộc gọi đã kết thúc vào hội thoại kênh "call". Trả về hội thoại (null nếu là gọi nội bộ / không có số).</summary>
    public async Task<Conversation?> RecordCall(Call call)
    {
        if (call.Direction == "internal" || string.IsNullOrEmpty(call.Phone)) return null;
        var ext = $"call:{call.Id}";
        if (await db.Messages.AnyAsync(m => m.ExternalId == ext)) return null;
        var agent = call.AgentId is int a ? await db.Users.FindAsync(a) : null;
        var (cu, ld, _) = await FindByPhone(call.Phone);
        var name = cu?.Name ?? ld?.Name ?? call.CallerName.NullIfEmpty() ?? call.Phone;
        var text = CallText(call, agent);
        var att = new Dictionary<string, object?>
        {
            ["type"] = "call", ["call_id"] = call.Id, ["direction"] = call.Direction, ["result"] = call.Result,
            ["talk_sec"] = call.TalkSec, ["ring_sec"] = call.RingSec, ["recording"] = !string.IsNullOrEmpty(call.Recording),
            ["agent_name"] = agent?.Name, ["extension"] = call.Extension,
        };
        var conv = await db.Conversations.FirstOrDefaultAsync(c => c.Channel == "call" && c.ExternalUserId == call.Phone);
        if (conv is null && (cu is not null || ld is not null || call.Direction == "out"))
        {   // khách đã có trong CRM (hoặc gọi ra): tạo sẵn hội thoại gắn khách để không sinh khách tiềm năng trùng
            conv = new Conversation
            {
                Channel = "call", ExternalUserId = call.Phone!, Name = name.Trunc(200), Contact = call.Phone, Status = call.Direction == "in" ? "open" : "closed",
                CustomerId = cu?.Id, LeadId = cu is null ? ld?.Id : null, Vip = cu?.Vip ?? false, CreatedAt = Clock.Now, LastMessageAt = Clock.Now,
            };
            db.Conversations.Add(conv);
            await db.SaveChangesAsync();
        }
        if (conv is not null)
        {
            conv.CustomerId ??= cu?.Id;
            if (conv.CustomerId is null) conv.LeadId ??= ld?.Id;
        }

        Message msg;
        ConversationSession? sess;
        if (call.Direction == "in")
        {
            msg = (await Ingest("call", call.Phone!, text, [new InAtt("call", null, Ready: att)], ext, null, "in", name: name, contact: call.Phone))!;
            conv = await db.Conversations.FindAsync(msg.ConversationId);
            sess = await CurrentSession(conv!);
            if (call.Result == "answered" && agent is not null)
            {   // nhân viên đã nghe máy = đã phản hồi khách
                var now = Clock.Now;
                if (conv!.OwnerId is null)
                {
                    conv.OwnerId = agent.Id; conv.AssignedAt = now; agent.LastAssignedAt = now;
                    SysNote(conv, $"{agent.Name} nghe máy — nhận xử lý");
                    await SessionOnAssign(conv, agent, "call");
                }
                conv.WaitingSince = null; conv.SlaDueAt = null; conv.SkipAgentId = null;
                conv.FirstResponseAt ??= call.AnsweredAt ?? now;
                if (conv.OwnerId == agent.Id) conv.Unread = 0;
                agent.LastReplyAt = now;
                if (sess is not null) { sess.FirstResponseAt ??= call.AnsweredAt ?? now; sess.ClaimedAt ??= call.AnsweredAt ?? now; }
            }
        }
        else
        {
            msg = new Message
            {
                ConversationId = conv!.Id, Direction = "out", Text = text, ExternalId = ext, SenderUserId = agent?.Id, CreatedAt = Clock.Now,
                Attachments = CallJson(new[] { att }),
            };
            if (call.Result == "answered" && agent is not null)
            {
                await OnAgentReply(conv, agent);
                sess = await SessionOnMessage(conv, "out", agent);
                sess.FirstResponseAt ??= call.AnsweredAt ?? Clock.Now;
            }
            else sess = await CurrentSession(conv);
            msg.SessionId = sess?.Id;
            db.Messages.Add(msg);
            conv.LastText = text.Trunc(300);
            conv.LastMessageAt = Clock.Now;
        }

        // dòng thời gian của khách hàng / khách tiềm năng
        var (rt, rid) = conv!.CustomerId is int ci ? ("customer", ci) : conv.LeadId is int li ? ("lead", li) : ("", 0);
        if (rid != 0)
            db.Activities.Add(new Activity { Kind = "call", RelatedType = rt, RelatedId = rid, UserId = agent?.Id, Content = text.Replace("📞 ", ""), CreatedAt = Clock.Now });
        call.ConversationId = conv.Id;
        call.CustomerId = conv.CustomerId;
        call.LeadId = conv.LeadId;
        await db.SaveChangesAsync();
        OpsLog.Event("call.end", conv, sess, agent, kv: new
        {
            call = call.Id, direction = call.Direction, result = call.Result, ext = call.Extension, ring_sec = call.RingSec,
            talk_sec = call.TalkSec, recording = call.Recording is not null, cause = call.HangupCause,
        });
        poke.Send("msg");
        return conv;
    }

    static string CallJson(object v) => System.Text.Json.JsonSerializer.Serialize(v, Omini.Shared.Web.J.Opts);
}
