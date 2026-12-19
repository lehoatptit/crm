using Microsoft.EntityFrameworkCore;
using Omini.Shared.Data;

namespace Omini.Shared.Domain;

public sealed class CallAgent
{
    public int Id;
    public int Total;       // cuộc gọi nhân viên thực hiện / nghe máy trong ngày (không tính gọi nội bộ)
    public int Answered;    // trong đó đã kết nối
    public int Out;         // gọi ra
    public int TalkSec;     // tổng thời gian đàm thoại
}

/// <summary>Số liệu tương tác theo kênh trong ngày, dùng chung cho Giám sát và Bảng điều khiển.
/// Tin nhắn chat / email / Zalo / WhatsApp / Messenger tách khỏi cuộc gọi để một cuộc gọi không bị đếm thành "tin gửi".</summary>
public static class ChannelStats
{
    /// <summary>Số tin nhắn nhân viên đã gửi (mọi kênh chat + email, trừ kênh cuộc gọi) theo nhân viên.</summary>
    public static async Task<Dictionary<int, int>> MsgOut(AppDb db, DateTime day) =>
        await (from m in db.Messages.AsNoTracking()
               join c in db.Conversations.AsNoTracking() on m.ConversationId equals c.Id
               where m.Direction == "out" && m.CreatedAt >= day && m.SenderUserId != null && c.Channel != "call"
               group m by m.SenderUserId!.Value into g
               select new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);

    public static async Task<Dictionary<int, CallAgent>> Calls(AppDb db, DateTime day)
    {
        var rows = await db.Calls.AsNoTracking().Where(c => c.AgentId != null && c.Direction != "internal" && c.StartedAt >= day)
            .Select(c => new { c.AgentId, c.Direction, c.Result, c.TalkSec }).ToListAsync();
        return rows.GroupBy(x => x.AgentId!.Value).ToDictionary(g => g.Key, g => new CallAgent
        {
            Id = g.Key, Total = g.Count(), Answered = g.Count(x => x.Result == "answered"), Out = g.Count(x => x.Direction == "out"), TalkSec = g.Sum(x => x.TalkSec),
        });
    }
}
