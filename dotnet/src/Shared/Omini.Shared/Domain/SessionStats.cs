using Microsoft.EntityFrameworkCore;
using Omini.Shared.Data;

namespace Omini.Shared.Domain;

public sealed class SessAgent
{
    public int Id;
    public int Sessions;        // phiên mở hoặc nhận trong ngày
    public int Closed;          // phiên đóng trong ngày
    public int? FrtSec;         // phản hồi đầu trung bình (theo lúc phản hồi)
    public double? SlaMetRate;
}

/// <summary>Số liệu case trong ngày theo nhân viên — dùng chung cho Giám sát và Bảng điều khiển để hai nơi luôn cùng số.</summary>
public static class SessionStats
{
    public static async Task<Dictionary<int, SessAgent>> Today(AppDb db, DateTime day, int slaSec)
    {
        var rows = await db.Sessions.AsNoTracking()
            .Where(s => s.AgentId != null && (s.OpenedAt >= day || s.ClaimedAt >= day || s.ClosedAt >= day || s.FirstResponseAt >= day))
            .Select(s => new { s.AgentId, s.OpenedAt, s.ClaimedAt, s.ClosedAt, s.FirstResponseAt }).ToListAsync();
        var res = new Dictionary<int, SessAgent>();
        foreach (var g in rows.GroupBy(x => x.AgentId!.Value))
        {
            var frts = g.Where(x => x.FirstResponseAt >= day).Select(x => (int)Math.Max(0, (x.FirstResponseAt!.Value - x.OpenedAt).TotalSeconds)).ToList();
            res[g.Key] = new SessAgent
            {
                Id = g.Key, Sessions = g.Count(x => x.OpenedAt >= day || x.ClaimedAt >= day), Closed = g.Count(x => x.ClosedAt >= day),
                FrtSec = frts.Count > 0 ? (int)Math.Round(frts.Average()) : null,
                SlaMetRate = slaSec > 0 && frts.Count > 0 ? Math.Round(100.0 * frts.Count(x => x <= slaSec) / frts.Count, 1) : null,
            };
        }
        return res;
    }
}
