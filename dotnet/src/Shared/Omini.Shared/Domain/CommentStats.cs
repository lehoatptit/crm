using Microsoft.EntityFrameworkCore;
using Omini.Shared.Data;

namespace Omini.Shared.Domain;

/// <summary>Số liệu xử lý bình luận Fanpage của một nhân viên.</summary>
public sealed class CmtAgent
{
    public int Id;
    public int Handled;          // bình luận đã xử lý trong kỳ (trả lời hoặc đánh dấu xong)
    public int Replies;          // số câu trả lời đã đăng lên Facebook trong kỳ
    public int Done;             // đánh dấu đã xử lý, không trả lời
    public int Pending;          // đang giao cho nhân viên và chưa xử lý (tại thời điểm hiện tại)
    public int Overdue;          // trong đó quá hạn phản hồi
    public int? FrtSec;          // thời gian phản hồi đầu trung bình
    public int FrtN;
    public int? OldestSec;       // bình luận chờ lâu nhất
}

/// <summary>Tổng hợp bình luận Fanpage trong kỳ. Dùng chung cho tổng quan, giám sát và báo cáo để mọi nơi cùng một số.</summary>
public sealed class CmtResult
{
    public int Received;         // bình luận khách viết trong kỳ
    public int Handled;          // đã xử lý bởi nhân viên trong kỳ
    public int Replies;          // câu trả lời nhân viên đã gửi
    public int Done;
    public int Auto;             // Trang tự động / trả lời trực tiếp trên Facebook (không qua nhân viên) cho bình luận trong kỳ
    public int Pending;          // đang chờ xử lý (hiện tại, mọi thời điểm)
    public int Unassigned;       // trong đó chưa giao
    public int Overdue;
    public int? OldestSec;
    public int? FrtSec;          // phản hồi đầu trung bình
    public double? SlaMetRate;   // % phản hồi đầu trong hạn
    public int SlaSec;
    public Dictionary<int, CmtAgent> Agents = new();

    public CmtAgent Agent(int id) => Agents.TryGetValue(id, out var a) ? a : Agents[id] = new CmtAgent { Id = id };

    public Dictionary<string, object?> Dict() => new()
    {
        ["received"] = Received, ["handled"] = Handled, ["replies"] = Replies, ["done"] = Done, ["auto"] = Auto,
        ["pending"] = Pending, ["unassigned"] = Unassigned, ["overdue"] = Overdue, ["oldest_wait_sec"] = OldestSec,
        ["avg_first_response_sec"] = FrtSec, ["sla_met_rate"] = SlaMetRate, ["sla_sec"] = SlaSec,
    };
}

public static class CommentStats
{
    /// <param name="slaSec">hạn phản hồi (giây); 0 → 15 phút</param>
    /// <param name="agentId">chỉ tính phần của một nhân viên (khi nhân viên xem số liệu của chính mình)</param>
    /// <param name="pageId">chỉ tính bình luận của bài thuộc Page Facebook này (null / rỗng = mọi Page)</param>
    public static async Task<CmtResult> Compute(AppDb db, DateTime from, DateTime to, int slaSec, int? agentId = null, string? pageId = null)
    {
        var ofPage = string.IsNullOrEmpty(pageId) ? null : db.FbPosts.Where(p => p.PageId == pageId).Select(p => p.Id);
        var sla = slaSec > 0 ? slaSec : 900;
        var now = Clock.Now;
        var r = new CmtResult { SlaSec = sla };

        // 1) bình luận khách viết trong kỳ
        var rec = db.FbComments.AsNoTracking().Where(c => !c.IsPage && c.Status != "removed" && c.CreatedTime >= from && c.CreatedTime < to);
        if (agentId is int a0) rec = rec.Where(c => c.AssigneeId == a0 || c.RepliedBy == a0);
        if (ofPage is not null) rec = rec.Where(c => ofPage.Contains(c.PostId));
        var recv = await rec.Select(c => new { c.Status, c.RepliedBy }).ToListAsync();
        r.Received = recv.Count;
        r.Auto = recv.Count(c => c.Status == "replied" && c.RepliedBy == null);

        // 2) bình luận nhân viên xử lý trong kỳ (tính theo lúc xử lý, không phụ thuộc lúc khách viết)
        var hq = db.FbComments.AsNoTracking().Where(c => !c.IsPage && c.RepliedBy != null && c.RepliedAt >= from && c.RepliedAt < to);
        if (agentId is int a1) hq = hq.Where(c => c.RepliedBy == a1);
        if (ofPage is not null) hq = hq.Where(c => ofPage.Contains(c.PostId));
        var frts = new List<int>();
        foreach (var c in await hq.Select(c => new { c.RepliedBy, c.Status, c.CreatedTime, c.RepliedAt }).ToListAsync())
        {
            var a = r.Agent(c.RepliedBy!.Value);
            a.Handled++; r.Handled++;
            if (c.Status == "done") { a.Done++; r.Done++; continue; }
            var sec = (int)Math.Max(0, (c.RepliedAt!.Value - c.CreatedTime).TotalSeconds);
            frts.Add(sec); a.FrtN++; a.FrtSec = (int)Math.Round(((a.FrtSec ?? 0) * (double)(a.FrtN - 1) + sec) / a.FrtN);
        }
        if (frts.Count > 0) { r.FrtSec = (int)Math.Round(frts.Average()); r.SlaMetRate = Math.Round(100.0 * frts.Count(x => x <= sla) / frts.Count, 1); }

        // 3) câu trả lời đã gửi
        var pq = db.FbComments.AsNoTracking().Where(c => c.IsPage && c.RepliedBy != null && c.CreatedTime >= from && c.CreatedTime < to);
        if (agentId is int a2) pq = pq.Where(c => c.RepliedBy == a2);
        if (ofPage is not null) pq = pq.Where(c => ofPage.Contains(c.PostId));
        foreach (var g in await pq.GroupBy(c => c.RepliedBy!.Value).Select(g => new { g.Key, N = g.Count() }).ToListAsync())
        { r.Agent(g.Key).Replies = g.N; r.Replies += g.N; }

        // 4) đang chờ (hiện tại)
        var wq = db.FbComments.AsNoTracking().Where(c => !c.IsPage && c.Status == "new");
        if (agentId is int a3) wq = wq.Where(c => c.AssigneeId == a3);
        if (ofPage is not null) wq = wq.Where(c => ofPage.Contains(c.PostId));
        foreach (var c in await wq.Select(c => new { c.AssigneeId, c.CreatedTime }).ToListAsync())
        {
            var w = (int)Math.Max(0, (now - c.CreatedTime).TotalSeconds);
            r.Pending++; if (w > sla) r.Overdue++;
            r.OldestSec = Math.Max(r.OldestSec ?? 0, w);
            if (c.AssigneeId is not int uid) { r.Unassigned++; continue; }
            var a = r.Agent(uid);
            a.Pending++; if (w > sla) a.Overdue++;
            a.OldestSec = Math.Max(a.OldestSec ?? 0, w);
        }
        return r;
    }
}
