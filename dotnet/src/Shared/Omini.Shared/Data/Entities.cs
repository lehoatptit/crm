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
    public string? PageId { get; set; }               // Messenger: Page Facebook nhận / gửi tin của hội thoại này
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
    public string? Reactions { get; set; }            // cảm xúc của khách thả vào tin nhắn (Messenger) — JSON {emoji, reaction}
    public DateTime? ReactionAt { get; set; }         // lần cuối đổi cảm xúc (để giao diện tự cập nhật)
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
    public string? Attachments { get; set; }          // JSON: ảnh / video / tệp / sticker đính kèm
    public string? Reactions { get; set; }            // JSON {"❤️":[userId,...]} — cảm xúc đồng nghiệp thả vào tin
    public DateTime? ReactionAt { get; set; }         // lần cuối đổi cảm xúc (để giao diện tự cập nhật)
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
    public string? PageId { get; set; }               // id Page Facebook sở hữu bài viết
    public string? Message { get; set; }
    public string? Picture { get; set; }
    public string? Permalink { get; set; }
    public DateTime CreatedTime { get; set; } = Clock.Now;
    public int? OwnerId { get; set; }
    public string? MediaType { get; set; }            // photo | video | album | link ... (bài đăng video / reels → video)
    public string? VideoId { get; set; }              // id video trên Facebook — lấy link phát mới mỗi lần xem (link CDN hết hạn)
    public DateTime? FbUpdatedAt { get; set; }        // updated_time của Facebook (đổi khi có bình luận mới) — để đồng bộ tăng dần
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
    public string? AttachmentType { get; set; }       // photo | sticker | animated_image | video | share...
    public string? Reactions { get; set; }            // số cảm xúc theo loại (JSON {"LIKE":3,"LOVE":1})
    public int ReactionTotal { get; set; }
    public string? PageReaction { get; set; }         // cảm xúc của chính Trang trên bình luận (LIKE / NONE)
    public DateTime? ReactionsAt { get; set; }        // lần cuối lấy cảm xúc từ Facebook
    public DateTime? ReactionChangedAt { get; set; }  // lần cuối số cảm xúc thật sự thay đổi (giao diện tự cập nhật theo mốc này)
    public DateTime CreatedAt { get; set; } = Clock.Now;
}

/// <summary>Bài soạn trong CRM để đăng lên Fanpage: nháp → (chờ duyệt) → hẹn giờ / đang đăng → đã đăng | lỗi | bị từ chối.</summary>
public class FbPagePost
{
    public int Id { get; set; }
    public string? PageId { get; set; }               // Page Facebook sẽ đăng (null = Page mặc định)
    public string? GroupId { get; set; }              // các bài tạo cùng lúc để đăng một nội dung lên nhiều Page dùng chung mã nhóm
    public string Status { get; set; } = "draft";     // draft | pending | scheduled | publishing | published | failed | rejected
    public string Kind { get; set; } = "photo";       // photo | video | link | text
    public string? Message { get; set; }
    public string? Link { get; set; }
    public string? Media { get; set; }                // JSON mảng id tệp tải lên (files.uploads), theo thứ tự
    public DateTime? ScheduledAt { get; set; }        // giờ đăng (UTC); null = đăng ngay khi duyệt / bấm đăng
    public string? FirstComment { get; set; }         // bình luận đầu tiên của Trang sau khi đăng
    public int? AssigneeId { get; set; }              // nhân viên phụ trách bình luận của bài
    public int? CreatedBy { get; set; }
    public int? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? RejectReason { get; set; }
    public int? CampaignId { get; set; }              // thuộc chiến dịch đăng bài nào
    public string? Theme { get; set; }                // chủ đề / trụ cột nội dung của bài trong chiến dịch
    public string? FbPostId { get; set; }             // id bài trên Facebook sau khi đăng
    public string? FbVideoId { get; set; }
    public string? Error { get; set; }
    public int Attempts { get; set; }
    public DateTime? PublishedAt { get; set; }
    public DateTime CreatedAt { get; set; } = Clock.Now;
    public DateTime UpdatedAt { get; set; } = Clock.Now;
}

/// <summary>Chiến dịch đăng bài Fanpage: một chuỗi bài có mục tiêu, thời gian, hashtag riêng và lịch đăng.</summary>
public class FbPageCampaign
{
    public int Id { get; set; }
    public string? PageId { get; set; }               // Page Facebook của chiến dịch (null = Page mặc định)
    public string Name { get; set; } = "";
    public string Goal { get; set; } = "engage";      // awareness | sales | engage | recruit | event
    public string? Description { get; set; }
    public string Status { get; set; } = "draft";     // draft | running | ended
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public string? Hashtag { get; set; }              // tự gắn vào cuối mỗi bài khi đăng (nếu bài chưa có)
    public int? AssigneeId { get; set; }
    public string? FirstComment { get; set; }
    public string? Plan { get; set; }                 // JSON: thứ trong tuần, giờ đăng, chủ đề (để dựng lại / thêm bài)
    public int? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = Clock.Now;
    public DateTime UpdatedAt { get; set; } = Clock.Now;
}

/// <summary>Mẫu bài viết Fanpage (khuyến mãi, chúc lễ, tuyển dụng...).</summary>
public class FbPostTemplate
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Category { get; set; }
    public string Message { get; set; } = "";
    public int? CreatedBy { get; set; }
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

// ======================================================= schema sales (telesale)
/// <summary>Chiến dịch gọi ra: tập data, nhân viên tham gia, quy tắc gọi lại / thu hồi / giờ được gọi, kịch bản.</summary>
public class TsCampaign
{
    public int Id { get; set; }
    public string? Code { get; set; }                 // mã chiến dịch, vd. CD2612-0007
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string Status { get; set; } = "draft";     // draft | running | paused | ended
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public string? Members { get; set; }              // id nhân viên tham gia, "1,2,3"
    public string? Script { get; set; }               // kịch bản gọi (mỗi đoạn cách nhau một dòng trống)
    public string? Fields { get; set; }               // tên các trường thông tin thêm của khách (JSON mảng), theo thứ tự cột khi nhập
    public int MaxAttempts { get; set; } = 3;         // số lần gọi tối đa khi không nghe máy / máy bận
    public int RetryMinutes { get; set; } = 120;      // gọi lại tự động sau bao lâu
    public int ReclaimDays { get; set; } = 3;         // data đã chia mà chưa gọi sau N ngày → trả về kho chung
    public int DailyCap { get; set; }                 // tối đa data mới nhận/người/ngày (0 = không giới hạn)
    public string CallFrom { get; set; } = "08:00";   // khung giờ được gọi (giờ Việt Nam)
    public string CallTo { get; set; } = "20:00";
    public bool SkipSunday { get; set; }
    public int? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = Clock.Now;
    public DateTime UpdatedAt { get; set; } = Clock.Now;
}

/// <summary>Một số điện thoại trong chiến dịch (data gọi).</summary>
public class TsContact
{
    public int Id { get; set; }
    public int CampaignId { get; set; }
    public string Name { get; set; } = "";
    public string Phone { get; set; } = "";
    public string PhoneTail { get; set; } = "";
    public string? Phone2 { get; set; }               // số phụ
    public string? ExternalId { get; set; }           // mã khách hàng của đơn vị (CIF, mã hợp đồng...)
    public string? Email { get; set; }
    public string? Info { get; set; }                 // ghi chú khi nhập (sản phẩm cũ, khu vực...)
    public string? Data { get; set; }                 // các trường thông tin thêm (JSON {tên: giá trị})
    public string? Source { get; set; }
    public int? LeadId { get; set; }
    public int? CustomerId { get; set; }
    public int? AgentId { get; set; }                 // nhân viên đang giữ data
    public DateTime? AssignedAt { get; set; }
    public string State { get; set; } = "new";        // new | retry | callback | done | dnc
    public string? LastResult { get; set; }
    public int Attempts { get; set; }
    public DateTime? NextCallAt { get; set; }
    public DateTime? LastCallAt { get; set; }
    public int? LockedBy { get; set; }                // đang mở trên màn Gọi tiếp của nhân viên này
    public DateTime? LockedAt { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = Clock.Now;
    public DateTime UpdatedAt { get; set; } = Clock.Now;
}

/// <summary>Kết quả một lần gọi (nhân viên chọn sau cuộc gọi).</summary>
public class TsAttempt
{
    public int Id { get; set; }
    public int CampaignId { get; set; }
    public int ContactId { get; set; }
    public int? AgentId { get; set; }
    public int? CallId { get; set; }
    public string Result { get; set; } = "";
    public string? Note { get; set; }
    public DateTime? CallbackAt { get; set; }
    public int TalkSec { get; set; }
    public int AttemptNo { get; set; } = 1;           // lần gọi thứ mấy tới số này
    public bool Connected { get; set; }               // khách đã nghe máy (khác không nghe / bận / sai số)
    public decimal? Amount { get; set; }              // doanh số / giá trị hợp đồng khi chốt
    public string? Product { get; set; }              // sản phẩm chốt
    public DateOnly DayVn { get; set; }               // ngày theo giờ Việt Nam (lọc báo cáo, dùng chỉ mục)
    public short HourVn { get; set; }                 // giờ theo giờ Việt Nam (0–23)
    public DateTime CreatedAt { get; set; } = Clock.Now;
}

/// <summary>Bảng tổng hợp theo ngày × chiến dịch × nhân viên — cập nhật ngay khi lưu kết quả, báo cáo đọc từ đây (không quét bảng attempts).</summary>
public class TsDailyStat
{
    public DateOnly Day { get; set; }
    public int CampaignId { get; set; }
    public int AgentId { get; set; }                  // 0 = không rõ
    public int Attempts { get; set; }
    public int Connected { get; set; }
    public int FirstTouch { get; set; }               // lần gọi đầu tiên tới một số (độ phủ data)
    public int Noanswer { get; set; }
    public int Busy { get; set; }
    public int Wrong { get; set; }
    public int Callback { get; set; }
    public int Interested { get; set; }
    public int Won { get; set; }
    public int Rejected { get; set; }
    public int Dnc { get; set; }
    public long TalkSec { get; set; }
    public decimal Amount { get; set; }
    public DateTime UpdatedAt { get; set; } = Clock.Now;
}

/// <summary>Danh sách không gọi (khách từ chối, sai số...).</summary>
public class TsDnc
{
    public int Id { get; set; }
    public string Phone { get; set; } = "";
    public string PhoneTail { get; set; } = "";
    public string? Reason { get; set; }
    public int? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = Clock.Now;
}

// ======================================================= schema system
public class Setting
{
    public string Key { get; set; } = "";
    public string? Value { get; set; }
}


/// <summary>Một Page Facebook đã kết nối (hệ thống quản lý nhiều Page). Mã truy cập Trang lưu ở đây, không bao giờ trả ra API.</summary>
public class FbPageAcct
{
    public int Id { get; set; }
    public string PageId { get; set; } = "";          // id Page trên Facebook
    public string Name { get; set; } = "";
    public string? Picture { get; set; }
    public string? Category { get; set; }
    [JsonIgnore] public string? Token { get; set; }   // Page access token
    public bool Active { get; set; } = true;          // tắt = ngừng đồng bộ / đăng bài, vẫn giữ dữ liệu
    public bool IsDefault { get; set; }
    public int? ConnectedBy { get; set; }
    public DateTime? CheckedAt { get; set; }
    public string? CheckError { get; set; }           // lỗi gần nhất khi kiểm tra mã (hết hạn, thu hồi quyền...)
    public DateTime CreatedAt { get; set; } = Clock.Now;
}
