using System.Text.Json;
using System.Text.Json.Nodes;
using Omini.Shared.Data;
using Omini.Shared.Web;

namespace Omini.Shared.Domain;

/// <summary>Định dạng JSON dùng chung (ticket_dict, survey_dict, sessions.as_dict, conv_dict, msg_dict của bản Python).</summary>
public static class Dicts
{
    public static object? Ticket(CaseTicket? t, Dictionary<int, string> names) => t is null ? null : new Dictionary<string, object?>
    {
        ["id"] = t.Id, ["code"] = t.Code, ["session_id"] = t.SessionId, ["conversation_id"] = t.ConversationId,
        ["channel"] = t.Channel, ["agent_id"] = t.AgentId, ["agent_name"] = names.Get(t.AgentId), ["category"] = t.Category,
        ["result"] = t.Result, ["result_label"] = Labels.Results.GetValueOrDefault(t.Result, t.Result), ["note"] = t.Note,
        ["created_by"] = t.CreatedBy, ["created_by_name"] = names.Get(t.CreatedBy) ?? (t.CreatedBy is null ? "Hệ thống" : null),
        ["created_at"] = t.CreatedAt, ["updated_at"] = t.UpdatedAt, ["updated_by_name"] = names.Get(t.UpdatedBy),
    };

    public static object? Survey(Survey? s) => s is null ? null : new Dictionary<string, object?>
    {
        ["id"] = s.Id, ["score"] = s.Score, ["comment"] = s.Comment, ["sent_at"] = s.SentAt, ["send_status"] = s.SendStatus,
        ["send_error"] = s.SendError, ["answered_at"] = s.AnsweredAt, ["answered_via"] = s.AnsweredVia,
    };

    public static int? Sec(DateTime? a, DateTime? b) => a is { } x && b is { } y && y >= x ? (int)(y - x).TotalSeconds : null;

    public static Dictionary<string, object?> Session(ConversationSession s, Dictionary<int, string> names)
    {
        var end = s.ClosedAt ?? Clock.Now;
        return new()
        {
            ["id"] = s.Id, ["code"] = s.Code, ["seq"] = s.Seq, ["conversation_id"] = s.ConversationId, ["channel"] = s.Channel,
            ["opened_at"] = s.OpenedAt, ["opened_by"] = s.OpenedBy, ["claimed_at"] = s.ClaimedAt,
            ["first_response_at"] = s.FirstResponseAt, ["closed_at"] = s.ClosedAt, ["close_reason"] = s.CloseReason,
            ["agent_id"] = s.AgentId, ["agent_name"] = names.Get(s.AgentId), ["closed_by_name"] = names.Get(s.ClosedById),
            ["msgs_in"] = s.MsgsIn, ["msgs_out"] = s.MsgsOut, ["transfers"] = s.Transfers,
            ["duration_sec"] = (int)(end - s.OpenedAt).TotalSeconds,
            ["first_response_sec"] = s.FirstResponseAt is { } f ? (int)(f - s.OpenedAt).TotalSeconds : null,
        };
    }

    public static JsonObject Conv(Conversation c, Dictionary<int, string> names, Dictionary<int, string>? teams = null)
    {
        var d = J.Obj(c);
        d["owner_name"] = names.Get(c.OwnerId);
        d["last_owner_name"] = names.Get(c.LastOwnerId);
        if (teams is not null) d["team_name"] = teams.Get(c.TeamId);
        return d;
    }

    public static JsonArray Atts(string? json)
    {
        if (string.IsNullOrEmpty(json)) return [];
        try { return JsonNode.Parse(json) as JsonArray ?? []; } catch (JsonException) { return []; }
    }

    public static JsonObject Msg(Message m, Dictionary<int, string> names)
    {
        var d = J.Obj(m);
        d["attachments"] = Atts(m.Attachments);
        d["sender_name"] = names.Get(m.SenderUserId);
        return d;
    }

    /// <summary>Đoạn xem trước tin nhắn (channels.preview).</summary>
    public static string Preview(string? text, JsonArray? atts)
    {
        if (!string.IsNullOrEmpty(text)) return text.Length > 300 ? text[..300] : text;
        if (atts is { Count: > 0 })
        {
            var t = atts[0]?["type"]?.GetValue<string>();
            return t switch
            {
                "image" => "[Hình ảnh]", "file" => "[Tệp]", "audio" => "[Âm thanh]", "video" => "[Video]", "sticker" => "[Sticker]",
                _ => "[Đính kèm]",
            };
        }
        return "";
    }

    public static string Trunc(this string? s, int n) => s is null ? "" : s.Length <= n ? s : s[..n];
    public static string? NullIfEmpty(this string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}
