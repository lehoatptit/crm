using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Omini.Shared.Data;
using Omini.Shared.Domain;
using Omini.Shared.Files;
using Omini.Shared.Logging;
using Omini.Shared.Web;

namespace Omini.Conversations;

public class CaseError(string msg, int status = 400) : ApiError(status, msg);

/// <summary>Đóng case: phiếu hỗ trợ (mỗi phiên đúng MỘT phiếu) + khảo sát hài lòng CSAT 1–5 (cases.py).</summary>
public partial class OmniCore
{
    static readonly Regex ScoreRe = new(@"^\s*([1-5])\s*(?:/\s*5)?\s*(?:sao|điểm|diem|đ|d|\*|⭐|★|️)*\s*[.!]*\s*$", RegexOptions.IgnoreCase);

    static string TicketCode(CaseTicket t) => $"PH-{(t.CreatedAt + Clock.Vn):yyMMdd}-{t.Id:D5}";

    async Task<CaseTicket> MakeTicket(Conversation conv, ConversationSession sess, User? user, string? category, string result, string? note)
    {
        if (await db.CaseTickets.AnyAsync(t => t.SessionId == sess.Id))
            throw new CaseError($"Phiên {sess.Code} đã có phiếu hỗ trợ", 409);
        var t = new CaseTicket
        {
            SessionId = sess.Id, ConversationId = conv.Id, Channel = conv.Channel, AgentId = sess.AgentId ?? conv.OwnerId,
            Category = category, Result = result, Note = note, CreatedBy = user?.Id, CreatedAt = Clock.Now,
        };
        db.CaseTickets.Add(t);
        await db.SaveChangesAsync(); // UNIQUE(session_id) chặn bấm đúp ở tiến trình khác
        t.Code = TicketCode(t);
        await db.SaveChangesAsync();
        OpsLog.Event("ticket.create", conv, sess, user, kv: new { ticket = t.Code, category, result, note = OpsLog.TextField(note) });
        return t;
    }

    /// <summary>Nhân viên đóng case: ghi phiếu, đóng phiên, rồi (tùy chọn) gửi khảo sát.</summary>
    public async Task<(CaseTicket, Survey?)> CloseCase(Conversation conv, User user, string? category, string? result, string? note, bool? sendSurvey)
    {
        if (conv.Status != "open") throw new CaseError("Tương tác đã đóng");
        var c = await Cfg();
        note = note?.Trim().NullIfEmpty();
        result = result is not null && Labels.Results.ContainsKey(result) && result != "auto" ? result : "resolved";
        category = category?.Trim().Trunc(60).NullIfEmpty();
        if ((c.Get("ticket_note_required") ?? "1") == "1" && note is null)
            throw new CaseError("Vui lòng ghi chú nội dung hỗ trợ trước khi đóng case");
        var sess = await EnsureSession(conv, "agent", "close_without_session", user);
        var t = await MakeTicket(conv, sess, user, category, result, note);
        await CloseConv(conv, user);
        SysNote(conv, $"Đã lưu phiếu hỗ trợ {t.Code} · {Labels.Results[result]}" + (category is not null ? $" · {category}" : ""));
        await db.SaveChangesAsync();
        var want = sendSurvey ?? c.Get("survey_enabled") == "1";
        var sv = want ? await SendSurveyMsg(conv, sess, user) : null;
        return (t, sv);
    }

    public async Task<ConversationSession?> AutoCloseTicket(Conversation conv, int hours)
    {
        var sess = await CurrentSession(conv);
        if (sess is not null && !await db.CaseTickets.AnyAsync(t => t.SessionId == sess.Id))
            await MakeTicket(conv, sess, null, null, "auto", $"Hệ thống tự đóng sau {hours} giờ không có tương tác");
        return sess;
    }

    static string Render(string text, Conversation conv, User? agent, string? link) =>
        text.Replace("{ten_khach}", conv.Name ?? "anh/chị")
            .Replace("{ten_nhan_vien}", agent?.Name ?? "nhân viên")
            .Replace("{lien_ket}", link is not null ? $" hoặc bấm vào liên kết: {link}" : "")
            .Replace("{link}", link ?? "");

    static string UrlToken(int n)
    {
        var s = Convert.ToBase64String(RandomNumberGenerator.GetBytes(n)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return s;
    }

    public async Task<Survey?> SendSurveyMsg(Conversation conv, ConversationSession sess, User? user)
    {
        if (await db.Surveys.AnyAsync(s => s.SessionId == sess.Id)) return null; // mỗi case một khảo sát
        var c = await Cfg();
        var agent = sess.AgentId is int a ? await db.Users.FindAsync(a) : user;
        var sv = new Survey
        {
            Token = UrlToken(18)[..24], SessionId = sess.Id, ConversationId = conv.Id, Channel = conv.Channel,
            AgentId = agent?.Id, SentAt = Clock.Now,
        };
        db.Surveys.Add(sv);
        await db.SaveChangesAsync();
        var b = FileStore.PublicBase;
        var link = b != "" && conv.Channel is not ("web" or "app") ? $"{b}/survey/{sv.Token}" : null;
        var text = Render(c.Or("survey_text", RoutingCfg.Defaults["survey_text"]), conv, agent, link);
        if (conv.Channel is "web" or "app") // khung chat hiện các ngôi sao để bấm
            text = Render("Anh/chị hài lòng với hỗ trợ của {ten_nhan_vien} chứ? Vui lòng chọn số sao bên dưới.", conv, agent, null);
        var m = new Message
        {
            ConversationId = conv.Id, Direction = "out", Text = text, SessionId = sess.Id, CreatedAt = Clock.Now,
            Attachments = $"[{{\"type\": \"survey\", \"token\": \"{sv.Token}\"}}]",
        };
        try { m.ExternalId = await Send(conv, text); }
        catch (Exception e)
        {
            m.Status = "failed"; m.Error = e.Message.Trunc(500);
            sv.SendStatus = "failed"; sv.SendError = m.Error;
        }
        db.Messages.Add(m);
        OpsLog.Event("survey.sent", conv, sess, user, sv.SendStatus == "failed" ? LogLevel.Warning : LogLevel.Information,
            new { status = sv.SendStatus, error = sv.SendError });
        await db.SaveChangesAsync();
        return sv;
    }

    async Task Record(Survey sv, int score, string? comment, string via)
    {
        sv.Score = score;
        if (comment is not null) sv.Comment = comment.Trim().Trunc(2000).NullIfEmpty() ?? sv.Comment;
        sv.AnsweredAt ??= Clock.Now;
        sv.AnsweredVia ??= via;
        var conv = await db.Conversations.FindAsync(sv.ConversationId);
        var sess = await db.Sessions.FindAsync(sv.SessionId);
        OpsLog.Event("survey.answer", conv, sess, kv: new { score, via, comment = OpsLog.TextField(sv.Comment) });
    }

    /// <summary>Khách trả lời khảo sát bằng một con số trên kênh nhắn tin: ghi nhận, không mở lại case.</summary>
    public async Task<bool> SurveyReply(Conversation conv, Message msg, string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        var m = ScoreRe.Match(text);
        if (!m.Success) return false;
        var c = await Cfg();
        var h = RoutingCfg.Int(c, "survey_hours");
        var since = Clock.Now.AddHours(-(h == 0 ? 48 : h));
        var sv = await db.Surveys.Where(s => s.ConversationId == conv.Id && s.Score == null && s.SentAt >= since)
            .OrderByDescending(s => s.Id).FirstOrDefaultAsync();
        if (sv is null) return false;
        await Record(sv, int.Parse(m.Groups[1].Value), null, "reply");
        msg.SessionId = sv.SessionId;
        await db.SaveChangesAsync();
        var thanks = c.Or("survey_thanks", RoutingCfg.Defaults["survey_thanks"]);
        var outm = new Message { ConversationId = conv.Id, Direction = "out", Text = thanks, SessionId = sv.SessionId, CreatedAt = Clock.Now };
        try { outm.ExternalId = await Send(conv, thanks); }
        catch (Exception e) { outm.Status = "failed"; outm.Error = e.Message.Trunc(500); }
        db.Messages.Add(outm);
        SysNote(conv, $"Khách đánh giá {sv.Score}/5 sao");
        return true;
    }

    public async Task<Survey> AnswerSurvey(string token, int score, string? comment, string via)
    {
        var sv = await db.Surveys.FirstOrDefaultAsync(s => s.Token == token) ?? throw new CaseError("Không tìm thấy khảo sát", 404);
        if (sv.SentAt < Clock.Now.AddDays(-14)) throw new CaseError("Khảo sát đã hết hạn", 410);
        if (score is < 1 or > 5) throw new CaseError("Điểm đánh giá từ 1 đến 5");
        var first = sv.Score is null;
        await Record(sv, score, comment, via);
        if (first && await db.Conversations.FindAsync(sv.ConversationId) is { } conv)
            SysNote(conv, $"Khách đánh giá {sv.Score}/5 sao" + (sv.Comment is { Length: > 0 } cm ? $": “{cm.Trunc(200)}”" : ""));
        await db.SaveChangesAsync();
        return sv;
    }
}
