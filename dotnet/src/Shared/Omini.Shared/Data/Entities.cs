using System.Text.Json.Serialization;

namespace Omini.Shared.Data;

// Bảng và cột giữ nguyên tên như bản Python (snake_case) để API trả JSON y hệt và chuyển dữ liệu 1-1.
// Thời gian lưu là UTC "naive" (timestamp without time zone) — luôn tạo bằng Clock.Now.

// ======================================================= schema identity
public class User
{
    public int Id { get; set; }
    public string Email { get; set; } = "";
    public string Name { get; set; } = "";
    [JsonIgnore] public string PasswordHash { get; set; } = "";
    public string Role { get; set; } = "sales"; // admin | manager | leader | sales
    public bool Active { get; set; } = true;
    public DateTime CreatedAt { get; set; } = Clock.Now;
    // hồ sơ tiếp nhận / phân bổ
    public bool AcceptChats { get; set; } = true;
    public int? TeamId { get; set; }
    public string? Skills { get; set; }
    public int MaxChats { get; set; } = 5;
    public string Presence { get; set; } = "offline"; // online | busy | offline
    public string? PresenceReason { get; set; }
    public DateTime? PresenceSince { get; set; }
    public DateTime? PresenceAt { get; set; }
    public DateTime? LastAssignedAt { get; set; }
    public DateTime? LastReplyAt { get; set; }
}

public class Team
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public int? OverflowTeamId { get; set; }
    public int OverflowMinutes { get; set; }
    public DateTime CreatedAt { get; set; } = Clock.Now;
}

public class PresenceLog
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string Status { get; set; } = "";
    public string? Reason { get; set; }
    public DateTime StartedAt { get; set; } = Clock.Now;
    public DateTime? EndedAt { get; set; }
    public string? Source { get; set; }
}

// ======================================================= schema crm
public interface IOwned { int Id { get; } int? OwnerId { get; set; } }

public class Customer : IOwned
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "person";
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Company { get; set; }
    public string? Address { get; set; }
    public string? Source { get; set; }
    public string? Tags { get; set; }
    public string? Note { get; set; }
    public int? OwnerId { get; set; }
    public DateTime CreatedAt { get; set; } = Clock.Now;
    public bool Vip { get; set; }
}

public class Lead : IOwned
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Company { get; set; }
    public string? Source { get; set; }
    public string? Need { get; set; }
    public string Status { get; set; } = "new";
    public int? Score { get; set; }
    public string? AiReason { get; set; }
    public int? OwnerId { get; set; }
    public DateTime CreatedAt { get; set; } = Clock.Now;
}

public class Deal : IOwned
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public int? CustomerId { get; set; }
    public double Value { get; set; }
    public string Stage { get; set; } = "prospect";
    public DateOnly? CloseDate { get; set; }
    public string? Note { get; set; }
    public int? OwnerId { get; set; }
    public DateTime CreatedAt { get; set; } = Clock.Now;
    public DateTime UpdatedAt { get; set; } = Clock.Now;
}

public class TaskItem : IOwned
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public DateOnly? DueDate { get; set; }
    public string Priority { get; set; } = "normal";
    public bool Done { get; set; }
    public string? RelatedType { get; set; }
    public int? RelatedId { get; set; }
    public int? OwnerId { get; set; }
    public DateTime CreatedAt { get; set; } = Clock.Now;
}

public class Activity
{
    public int Id { get; set; }
    public string Kind { get; set; } = "note";
    public string Content { get; set; } = "";
    public string RelatedType { get; set; } = "";
    public int RelatedId { get; set; }
    public int? UserId { get; set; }
    public DateTime CreatedAt { get; set; } = Clock.Now;
}

// ======================================================= schema omni (hội thoại đa kênh)
public class Conversation
{
    public int Id { get; set; }
    public string Channel { get; set; } = "";
    public string ExternalUserId { get; set; } = "";
    public string? Name { get; set; }
    public string? Avatar { get; set; }
    public int? CustomerId { get; set; }
    public int? LeadId { get; set; }
    public int? OwnerId { get; set; }
    public string? LastText { get; set; }
    public DateTime LastMessageAt { get; set; } = Clock.Now;
    public int Unread { get; set; }
    public DateTime CreatedAt { get; set; } = Clock.Now;
    public string Status { get; set; } = "open";
    public int Priority { get; set; } = 1;
    public bool Vip { get; set; }
    public int? TeamId { get; set; }
    public string? Skill { get; set; }
    public string? Tags { get; set; }
    public DateTime? AssignedAt { get; set; }
    public int? LastOwnerId { get; set; }
    public int? SkipAgentId { get; set; }
    public DateTime? WaitingSince { get; set; }
    public DateTime? SlaDueAt { get; set; }
    public DateTime? FirstResponseAt { get; set; }
    public DateTime? AfterHoursRepliedAt { get; set; }
    public string? Subject { get; set; }
    public string? Contact { get; set; }
    public int? SessionId { get; set; }
}

public class Message
{
    public int Id { get; set; }
    public int ConversationId { get; set; }
    public string Direction { get; set; } = "in"; // in | out | note | sys
    public string? Text { get; set; }
    public string? Attachments { get; set; } // JSON
    public string? ExternalId { get; set; }
    public int? SenderUserId { get; set; }
    public string Status { get; set; } = "ok";
    public string? Error { get; set; }
    public DateTime CreatedAt { get; set; } = Clock.Now;
    public int? SessionId { get; set; }
}

public class ConversationSession
{
    public int Id { get; set; }
    public int ConversationId { get; set; }
    public int Seq { get; set; } = 1;
    public string Code { get; set; } = "";
    public string Channel { get; set; } = "";
    public DateTime OpenedAt { get; set; } = Clock.Now;
    public string OpenedBy { get; set; } = "customer";
    public int? AgentId { get; set; }
    public DateTime? ClaimedAt { get; set; }
    public DateTime? FirstResponseAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public int? ClosedById { get; set; }
    public string? CloseReason { get; set; }
    public int MsgsIn { get; set; }
    public int MsgsOut { get; set; }
    public int Transfers { get; set; }
}

public class CaseTicket
{
    public int Id { get; set; }
    public string? Code { get; set; }
    public int SessionId { get; set; }
    public int ConversationId { get; set; }
    public string Channel { get; set; } = "";
    public int? AgentId { get; set; }
    public string? Category { get; set; }
    public string Result { get; set; } = "resolved";
    public string? Note { get; set; }
    public int? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = Clock.Now;
    public DateTime? UpdatedAt { get; set; }
    public int? UpdatedBy { get; set; }
}

public class Survey
{
    public int Id { get; set; }
    public string Token { get; set; } = "";
    public int SessionId { get; set; }
    public int ConversationId { get; set; }
    public string Channel { get; set; } = "";
    public int? AgentId { get; set; }
    public DateTime SentAt { get; set; } = Clock.Now;
    public string SendStatus { get; set; } = "ok";
    public string? SendError { get; set; }
    public int? Score { get; set; }
    public string? Comment { get; set; }
    public DateTime? AnsweredAt { get; set; }
    public string? AnsweredVia { get; set; }
}

public class RoutingRule
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Position { get; set; }
    public bool Active { get; set; } = true;
    public string? Channel { get; set; }
    public string? Keywords { get; set; }
    public bool VipOnly { get; set; }
    public int? TeamId { get; set; }
    public string? Skill { get; set; }
    public int? Priority { get; set; }
}

public class QuickReply
{
    public int Id { get; set; }
    public string Shortcut { get; set; } = "";
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public int? OwnerId { get; set; }
    public DateTime CreatedAt { get; set; } = Clock.Now;
}

public class InternalMessage
{
    public int Id { get; set; }
    public string Room { get; set; } = "";
    public int UserId { get; set; }
    public string Text { get; set; } = "";
    public int? ConversationId { get; set; }
    public DateTime CreatedAt { get; set; } = Clock.Now;
}

public class InternalRead
{
    public int UserId { get; set; }
    public string Room { get; set; } = "";
    public int LastId { get; set; }
}

// ======================================================= schema social (Fanpage)
public class FbPost
{
    public int Id { get; set; }
    public string FbId { get; set; } = "";
    public string? Message { get; set; }
    public string? Picture { get; set; }
    public string? Permalink { get; set; }
    public DateTime CreatedTime { get; set; } = Clock.Now;
    public int? OwnerId { get; set; }
    public DateTime CreatedAt { get; set; } = Clock.Now;
}

public class FbComment
{
    public int Id { get; set; }
    public string FbId { get; set; } = "";
    public int PostId { get; set; }
    public string? ParentFbId { get; set; }
    public string? FromId { get; set; }
    public string? FromName { get; set; }
    public string? Message { get; set; }
    public string? Attachment { get; set; }
    public DateTime CreatedTime { get; set; } = Clock.Now;
    public bool IsPage { get; set; }
    public string Status { get; set; } = "new";
    public int? AssigneeId { get; set; }
    public int? RepliedBy { get; set; }
    public DateTime? RepliedAt { get; set; }
    public int? LeadId { get; set; }
    public DateTime CreatedAt { get; set; } = Clock.Now;
}

// ======================================================= schema files
public class Upload
{
    public int Id { get; set; }
    public string Token { get; set; } = "";
    public string Name { get; set; } = "";
    public string Mime { get; set; } = "";
    public string Kind { get; set; } = "file";
    public long Size { get; set; }
    public string Path { get; set; } = "";
    public string? Sha256 { get; set; }
    public string Source { get; set; } = "agent";
    public int? UploadedBy { get; set; }
    public int? ConversationId { get; set; }
    public DateTime CreatedAt { get; set; } = Clock.Now;
}

// ======================================================= schema voice (kênh gọi điện — tổng đài Asterisk / FreePBX)
/// <summary>Một cuộc gọi (gom mọi kênh SIP cùng Linkedid của Asterisk).</summary>
public class Call
{
    public int Id { get; set; }
    public string Linkedid { get; set; } = "";
    public string Direction { get; set; } = "in";   // in | out | internal
    public string State { get; set; } = "ringing";  // dialing | ringing | talking | ended
    public string? Result { get; set; }             // answered | missed | noanswer | busy | failed (khi đã kết thúc)
    public string? Phone { get; set; }              // số khách (đã chuẩn hóa)
    public string? CallerName { get; set; }
    public string? Did { get; set; }                // số tổng đài khách gọi vào
    public string? Extension { get; set; }          // máy lẻ nghe máy / gọi ra
    public int? AgentId { get; set; }
    public string? RingingExts { get; set; }        // các máy lẻ đang đổ chuông (popup)
    public string? Queue { get; set; }
    public DateTime StartedAt { get; set; } = Clock.Now;
    public DateTime? AnsweredAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public int RingSec { get; set; }
    public int TalkSec { get; set; }
    public string? Recording { get; set; }          // đường dẫn tệp ghi âm trên tổng đài
    public string? HangupCause { get; set; }
    public int? ConversationId { get; set; }
    public int? CustomerId { get; set; }
    public int? LeadId { get; set; }
    public int? CreatedBy { get; set; }             // người bấm gọi (click-to-call)
    public string? Note { get; set; }
    public DateTime UpdatedAt { get; set; } = Clock.Now;
}

/// <summary>Máy lẻ của nhân viên + thông tin đăng ký softphone WebRTC.</summary>
public class PbxExtension
{
    public int UserId { get; set; }
    public string Extension { get; set; } = "";
    [JsonIgnore] public string? SipPassword { get; set; }
    public bool Webrtc { get; set; } = true;
    public DateTime CreatedAt { get; set; } = Clock.Now;
}

// ======================================================= schema system
public class Setting
{
    public string Key { get; set; } = "";
    public string? Value { get; set; }
}
