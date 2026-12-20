using System.Text;
using Microsoft.EntityFrameworkCore;

namespace Omini.Shared.Data;

/// <summary>Thời gian hệ thống: UTC không kèm múi giờ (giống bản Python), giờ Việt Nam = UTC+7.</summary>
public static class Clock
{
    public static readonly TimeSpan Vn = TimeSpan.FromHours(7);
    public static DateTime Now => DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Unspecified);
    public static DateTime VnNow => Now + Vn;
    public static DateOnly VnToday => DateOnly.FromDateTime(VnNow);
    /// <summary>Thời điểm UTC của 00:00 giờ Việt Nam, lùi <paramref name="daysBack"/> ngày.</summary>
    public static DateTime VnMidnightUtc(int daysBack = 0) => VnNow.Date - Vn - TimeSpan.FromDays(daysBack);
    public static DateTime FromUnixMs(long ms) => DateTime.SpecifyKind(DateTime.UnixEpoch.AddMilliseconds(ms), DateTimeKind.Unspecified);
}

/// <summary>
/// Một CSDL PostgreSQL, mỗi module một schema: identity · crm · omni · social · files · system.
/// Service nào sở hữu schema nào được ghi rõ trong docs/KIEN_TRUC_DOTNET.md (mục 3).
/// </summary>
public class AppDb(DbContextOptions<AppDb> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Team> Teams => Set<Team>();
    public DbSet<PresenceLog> PresenceLogs => Set<PresenceLog>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Lead> Leads => Set<Lead>();
    public DbSet<Deal> Deals => Set<Deal>();
    public DbSet<TaskItem> Tasks => Set<TaskItem>();
    public DbSet<Activity> Activities => Set<Activity>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<ConversationSession> Sessions => Set<ConversationSession>();
    public DbSet<CaseTicket> CaseTickets => Set<CaseTicket>();
    public DbSet<Survey> Surveys => Set<Survey>();
    public DbSet<RoutingRule> RoutingRules => Set<RoutingRule>();
    public DbSet<QuickReply> QuickReplies => Set<QuickReply>();
    public DbSet<InternalMessage> InternalMessages => Set<InternalMessage>();
    public DbSet<InternalRead> InternalReads => Set<InternalRead>();
    public DbSet<FbPost> FbPosts => Set<FbPost>();
    public DbSet<FbComment> FbComments => Set<FbComment>();
    public DbSet<FbPagePost> FbPagePosts => Set<FbPagePost>();
    public DbSet<FbPostTemplate> FbPostTemplates => Set<FbPostTemplate>();
    public DbSet<FbPageCampaign> FbPageCampaigns => Set<FbPageCampaign>();
    public DbSet<FbPageAcct> FbPages => Set<FbPageAcct>();
    public DbSet<Upload> Uploads => Set<Upload>();
    public DbSet<Setting> Settings => Set<Setting>();
    public DbSet<Call> Calls => Set<Call>();
    public DbSet<PbxExtension> PbxExtensions => Set<PbxExtension>();
    public DbSet<TsCampaign> TsCampaigns => Set<TsCampaign>();
    public DbSet<TsContact> TsContacts => Set<TsContact>();
    public DbSet<TsAttempt> TsAttempts => Set<TsAttempt>();
    public DbSet<TsDnc> TsDnc => Set<TsDnc>();
    public DbSet<TsDailyStat> TsDailyStats => Set<TsDailyStat>();

    /// <summary>Bảng → (schema, tên bảng). Dùng chung cho Migrator khi chuyển dữ liệu từ bản Python.</summary>
    public static readonly (Type Type, string Schema, string Table)[] Map =
    [
        (typeof(Team), "identity", "teams"),
        (typeof(User), "identity", "users"),
        (typeof(PresenceLog), "identity", "presence_logs"),
        (typeof(Customer), "crm", "customers"),
        (typeof(Lead), "crm", "leads"),
        (typeof(Deal), "crm", "deals"),
        (typeof(TaskItem), "crm", "tasks"),
        (typeof(Activity), "crm", "activities"),
        (typeof(Conversation), "omni", "conversations"),
        (typeof(Message), "omni", "messages"),
        (typeof(ConversationSession), "omni", "conversation_sessions"),
        (typeof(CaseTicket), "omni", "case_tickets"),
        (typeof(Survey), "omni", "surveys"),
        (typeof(RoutingRule), "omni", "routing_rules"),
        (typeof(QuickReply), "omni", "quick_replies"),
        (typeof(InternalMessage), "omni", "internal_messages"),
        (typeof(InternalRead), "omni", "internal_reads"),
        (typeof(FbPost), "social", "fb_posts"),
        (typeof(FbComment), "social", "fb_comments"),
        (typeof(FbPagePost), "social", "page_posts"),
        (typeof(FbPostTemplate), "social", "post_templates"),
        (typeof(FbPageCampaign), "social", "page_campaigns"),
        (typeof(FbPageAcct), "social", "fb_pages"),
        (typeof(Upload), "files", "uploads"),
        (typeof(Setting), "system", "settings"),
        (typeof(Call), "voice", "calls"),
        (typeof(PbxExtension), "voice", "extensions"),
        (typeof(TsCampaign), "sales", "campaigns"),
        (typeof(TsContact), "sales", "contacts"),
        (typeof(TsAttempt), "sales", "attempts"),
        (typeof(TsDnc), "sales", "dnc"),
        (typeof(TsDailyStat), "sales", "daily_stats"),
    ];

    public static string Snake(string name)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsUpper(c))
            {
                if (i > 0 && (char.IsLower(name[i - 1]) || char.IsDigit(name[i - 1]))) sb.Append('_');
                sb.Append(char.ToLowerInvariant(c));
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        foreach (var (type, schema, table) in Map)
            b.Entity(type).ToTable(table, schema);

        b.Entity<Setting>().HasKey(x => x.Key);
        b.Entity<InternalRead>().HasKey(x => new { x.UserId, x.Room });

        // độ dài cột giống bản Python
        b.Entity<User>(e =>
        {
            e.Property(x => x.Email).HasMaxLength(200); e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.Name).HasMaxLength(200); e.Property(x => x.PasswordHash).HasMaxLength(300);
            e.Property(x => x.Role).HasMaxLength(20); e.Property(x => x.Skills).HasMaxLength(400);
            e.Property(x => x.Presence).HasMaxLength(10); e.Property(x => x.PresenceReason).HasMaxLength(120);
            e.HasIndex(x => x.TeamId);
        });
        b.Entity<Team>(e => { e.Property(x => x.Name).HasMaxLength(200); e.Property(x => x.Description).HasMaxLength(400); });
        b.Entity<PresenceLog>(e =>
        {
            e.Property(x => x.Status).HasMaxLength(10); e.Property(x => x.Reason).HasMaxLength(120); e.Property(x => x.Source).HasMaxLength(20);
            e.HasIndex(x => x.UserId); e.HasIndex(x => x.StartedAt); e.HasIndex(x => x.EndedAt);
        });
        b.Entity<Customer>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200); e.Property(x => x.Kind).HasMaxLength(20); e.Property(x => x.Phone).HasMaxLength(50);
            e.Property(x => x.Email).HasMaxLength(200); e.Property(x => x.Company).HasMaxLength(200); e.Property(x => x.Address).HasMaxLength(400);
            e.Property(x => x.Source).HasMaxLength(100); e.Property(x => x.Tags).HasMaxLength(400);
            e.HasIndex(x => x.Name); e.HasIndex(x => x.Phone); e.HasIndex(x => x.OwnerId);
        });
        b.Entity<Lead>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200); e.Property(x => x.Phone).HasMaxLength(50); e.Property(x => x.Email).HasMaxLength(200);
            e.Property(x => x.Company).HasMaxLength(200); e.Property(x => x.Source).HasMaxLength(100); e.Property(x => x.Status).HasMaxLength(20);
            e.HasIndex(x => x.Name); e.HasIndex(x => x.Phone); e.HasIndex(x => x.OwnerId);
        });
        b.Entity<Deal>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(200); e.Property(x => x.Stage).HasMaxLength(20);
            e.HasIndex(x => x.CustomerId); e.HasIndex(x => x.OwnerId);
        });
        b.Entity<TaskItem>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(300); e.Property(x => x.Priority).HasMaxLength(10); e.Property(x => x.RelatedType).HasMaxLength(20);
            e.HasIndex(x => x.OwnerId); e.HasIndex(x => new { x.RelatedType, x.RelatedId });
        });
        b.Entity<Activity>(e =>
        {
            e.Property(x => x.Kind).HasMaxLength(20); e.Property(x => x.RelatedType).HasMaxLength(20);
            e.HasIndex(x => x.RelatedType); e.HasIndex(x => x.RelatedId);
        });
        b.Entity<Conversation>(e =>
        {
            e.Property(x => x.Channel).HasMaxLength(20); e.Property(x => x.ExternalUserId).HasMaxLength(100);
            e.Property(x => x.Name).HasMaxLength(200); e.Property(x => x.Avatar).HasMaxLength(600); e.Property(x => x.LastText).HasMaxLength(300);
            e.Property(x => x.Status).HasMaxLength(10); e.Property(x => x.Skill).HasMaxLength(100); e.Property(x => x.Tags).HasMaxLength(400);
            e.Property(x => x.Subject).HasMaxLength(300); e.Property(x => x.Contact).HasMaxLength(300);
            e.HasIndex(x => new { x.Channel, x.ExternalUserId }).IsUnique();
            e.HasIndex(x => x.LastMessageAt); e.HasIndex(x => x.Status); e.HasIndex(x => x.WaitingSince);
            e.HasIndex(x => x.SessionId); e.HasIndex(x => x.OwnerId); e.HasIndex(x => x.CustomerId); e.HasIndex(x => x.LeadId);
        });
        b.Entity<Message>(e =>
        {
            e.Property(x => x.Direction).HasMaxLength(4); e.Property(x => x.ExternalId).HasMaxLength(200);
            e.Property(x => x.Status).HasMaxLength(10); e.Property(x => x.Error).HasMaxLength(500);
            e.HasIndex(x => x.ConversationId); e.HasIndex(x => x.ExternalId); e.HasIndex(x => x.SessionId); e.HasIndex(x => x.CreatedAt);
        });
        b.Entity<ConversationSession>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(40); e.Property(x => x.Channel).HasMaxLength(20);
            e.Property(x => x.OpenedBy).HasMaxLength(20); e.Property(x => x.CloseReason).HasMaxLength(40);
            e.HasIndex(x => x.ConversationId); e.HasIndex(x => x.Code); e.HasIndex(x => x.OpenedAt);
            e.HasIndex(x => x.AgentId); e.HasIndex(x => x.ClosedAt);
        });
        b.Entity<CaseTicket>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(30); e.HasIndex(x => x.Code).IsUnique();
            e.HasIndex(x => x.SessionId).IsUnique(); // mỗi phiên đúng MỘT phiếu
            e.Property(x => x.Channel).HasMaxLength(20); e.Property(x => x.Category).HasMaxLength(60); e.Property(x => x.Result).HasMaxLength(20);
            e.HasIndex(x => x.ConversationId); e.HasIndex(x => x.Channel); e.HasIndex(x => x.AgentId); e.HasIndex(x => x.CreatedAt);
        });
        b.Entity<Survey>(e =>
        {
            e.Property(x => x.Token).HasMaxLength(40); e.HasIndex(x => x.Token).IsUnique();
            e.HasIndex(x => x.SessionId).IsUnique();
            e.Property(x => x.Channel).HasMaxLength(20); e.Property(x => x.SendStatus).HasMaxLength(10);
            e.Property(x => x.SendError).HasMaxLength(500); e.Property(x => x.AnsweredVia).HasMaxLength(10);
            e.HasIndex(x => x.ConversationId); e.HasIndex(x => x.AgentId); e.HasIndex(x => x.SentAt); e.HasIndex(x => x.AnsweredAt);
        });
        b.Entity<RoutingRule>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200); e.Property(x => x.Channel).HasMaxLength(20);
            e.Property(x => x.Keywords).HasMaxLength(500); e.Property(x => x.Skill).HasMaxLength(100);
        });
        b.Entity<QuickReply>(e => { e.Property(x => x.Shortcut).HasMaxLength(50); e.Property(x => x.Title).HasMaxLength(200); e.HasIndex(x => x.Shortcut); });
        b.Entity<InternalMessage>(e => { e.Property(x => x.Room).HasMaxLength(50); e.HasIndex(x => x.Room); e.Property(x => x.Reactions).HasMaxLength(4000); e.HasIndex(x => x.ReactionAt).HasFilter("reaction_at IS NOT NULL"); });
        b.Entity<InternalRead>(e => e.Property(x => x.Room).HasMaxLength(50));
        b.Entity<FbPost>(e =>
        {
            e.Property(x => x.FbId).HasMaxLength(100); e.HasIndex(x => x.FbId).IsUnique();
            e.Property(x => x.Picture).HasMaxLength(1000); e.Property(x => x.Permalink).HasMaxLength(500); e.HasIndex(x => x.CreatedTime);
            e.Property(x => x.MediaType).HasMaxLength(30); e.Property(x => x.VideoId).HasMaxLength(100);
        });
        b.Entity<FbComment>(e =>
        {
            e.Property(x => x.FbId).HasMaxLength(100); e.HasIndex(x => x.FbId).IsUnique();
            e.Property(x => x.ParentFbId).HasMaxLength(100); e.Property(x => x.FromId).HasMaxLength(100);
            e.Property(x => x.FromName).HasMaxLength(200); e.Property(x => x.Attachment).HasMaxLength(1000); e.Property(x => x.Status).HasMaxLength(10);
            e.HasIndex(x => x.PostId); e.HasIndex(x => x.ParentFbId); e.HasIndex(x => x.CreatedTime); e.HasIndex(x => x.Status); e.HasIndex(x => x.AssigneeId);
            e.Property(x => x.AttachmentType).HasMaxLength(30); e.Property(x => x.Reactions).HasMaxLength(400); e.Property(x => x.PageReaction).HasMaxLength(10);
        });
        b.Entity<FbPagePost>(e =>
        {
            e.Property(x => x.Status).HasMaxLength(12); e.Property(x => x.Kind).HasMaxLength(10); e.Property(x => x.Link).HasMaxLength(1000);
            e.Property(x => x.Media).HasMaxLength(2000); e.Property(x => x.FirstComment).HasMaxLength(2000); e.Property(x => x.RejectReason).HasMaxLength(500);
            e.Property(x => x.FbPostId).HasMaxLength(100); e.Property(x => x.FbVideoId).HasMaxLength(100); e.Property(x => x.Error).HasMaxLength(1000);
            e.HasIndex(x => new { x.Status, x.ScheduledAt }); e.HasIndex(x => x.FbPostId); e.HasIndex(x => x.CreatedBy);
            e.Property(x => x.Theme).HasMaxLength(100); e.HasIndex(x => x.CampaignId).HasFilter("campaign_id IS NOT NULL");
        });
        b.Entity<FbPageCampaign>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200); e.Property(x => x.Goal).HasMaxLength(12); e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.Status).HasMaxLength(10); e.Property(x => x.Hashtag).HasMaxLength(60); e.Property(x => x.FirstComment).HasMaxLength(2000); e.Property(x => x.Plan).HasMaxLength(4000);
            e.HasIndex(x => x.Status);
        });
        b.Entity<FbPageAcct>(e =>
        {
            e.Property(x => x.PageId).HasMaxLength(40); e.HasIndex(x => x.PageId).IsUnique(); e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Picture).HasMaxLength(1000); e.Property(x => x.Category).HasMaxLength(100); e.Property(x => x.Token).HasMaxLength(1000); e.Property(x => x.CheckError).HasMaxLength(500);
        });
        b.Entity<FbComment>().HasIndex(x => x.ReactionChangedAt).HasFilter("reaction_changed_at IS NOT NULL");
        b.Entity<Message>().Property(x => x.Reactions).HasMaxLength(200);
        b.Entity<Message>().HasIndex(x => x.ReactionAt).HasFilter("reaction_at IS NOT NULL");
        b.Entity<FbPost>().Property(x => x.PageId).HasMaxLength(40);
        b.Entity<FbPost>().HasIndex(x => x.PageId);
        b.Entity<FbPagePost>().Property(x => x.PageId).HasMaxLength(40);
        b.Entity<FbPagePost>().HasIndex(x => x.PageId);
        b.Entity<FbPagePost>().Property(x => x.GroupId).HasMaxLength(40);
        b.Entity<FbPagePost>().HasIndex(x => x.GroupId).HasFilter("group_id IS NOT NULL");
        b.Entity<FbPageCampaign>().Property(x => x.PageId).HasMaxLength(40);
        b.Entity<Conversation>().Property(x => x.PageId).HasMaxLength(40);
        b.Entity<FbPostTemplate>(e => { e.Property(x => x.Name).HasMaxLength(200); e.Property(x => x.Category).HasMaxLength(60); });
        b.Entity<Upload>(e =>
        {
            e.Property(x => x.Token).HasMaxLength(40); e.HasIndex(x => x.Token).IsUnique();
            e.Property(x => x.Name).HasMaxLength(255); e.Property(x => x.Mime).HasMaxLength(120); e.Property(x => x.Kind).HasMaxLength(10);
            e.Property(x => x.Path).HasMaxLength(500); e.Property(x => x.Sha256).HasMaxLength(64); e.Property(x => x.Source).HasMaxLength(10);
            e.HasIndex(x => x.ConversationId);
        });
        b.Entity<Setting>(e => e.Property(x => x.Key).HasMaxLength(100));
        b.Entity<Call>(e =>
        {
            e.Property(x => x.Linkedid).HasMaxLength(150); e.HasIndex(x => x.Linkedid).IsUnique();
            e.Property(x => x.Direction).HasMaxLength(10); e.Property(x => x.State).HasMaxLength(10); e.Property(x => x.Result).HasMaxLength(10);
            e.Property(x => x.Phone).HasMaxLength(40); e.Property(x => x.CallerName).HasMaxLength(200); e.Property(x => x.Did).HasMaxLength(40);
            e.Property(x => x.Extension).HasMaxLength(20); e.Property(x => x.RingingExts).HasMaxLength(200); e.Property(x => x.Queue).HasMaxLength(60);
            e.Property(x => x.Recording).HasMaxLength(500); e.Property(x => x.HangupCause).HasMaxLength(60); e.Property(x => x.Note).HasMaxLength(500);
            e.HasIndex(x => x.StartedAt); e.HasIndex(x => x.Phone); e.HasIndex(x => x.AgentId); e.HasIndex(x => x.State);
            e.HasIndex(x => x.ConversationId); e.HasIndex(x => x.UpdatedAt);
        });
        b.Entity<PbxExtension>(e =>
        {
            e.HasKey(x => x.UserId); e.Property(x => x.UserId).ValueGeneratedNever();
            e.Property(x => x.Extension).HasMaxLength(20); e.HasIndex(x => x.Extension).IsUnique();
            e.Property(x => x.SipPassword).HasMaxLength(200);
        });
        b.Entity<TsCampaign>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200); e.Property(x => x.Description).HasMaxLength(1000); e.Property(x => x.Status).HasMaxLength(10);
            e.Property(x => x.Code).HasMaxLength(30); e.Property(x => x.Fields).HasMaxLength(4000);
            e.Property(x => x.Members).HasMaxLength(2000); e.Property(x => x.CallFrom).HasMaxLength(5); e.Property(x => x.CallTo).HasMaxLength(5);
            e.HasIndex(x => x.Status);
        });
        b.Entity<TsContact>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200); e.Property(x => x.Phone).HasMaxLength(40); e.Property(x => x.PhoneTail).HasMaxLength(12);
            e.Property(x => x.Phone2).HasMaxLength(40); e.Property(x => x.ExternalId).HasMaxLength(64); e.HasIndex(x => x.ExternalId);
            e.Property(x => x.Email).HasMaxLength(200); e.Property(x => x.Info).HasMaxLength(1000); e.Property(x => x.Source).HasMaxLength(100);
            e.Property(x => x.State).HasMaxLength(10); e.Property(x => x.LastResult).HasMaxLength(20); e.Property(x => x.Note).HasMaxLength(1000);
            e.HasIndex(x => new { x.CampaignId, x.PhoneTail }).IsUnique();
            e.HasIndex(x => new { x.CampaignId, x.State }); e.HasIndex(x => new { x.CampaignId, x.AgentId, x.State }); e.HasIndex(x => new { x.AgentId, x.State, x.NextCallAt });
            e.HasIndex(x => x.NextCallAt); e.HasIndex(x => x.LockedBy).HasFilter("locked_by IS NOT NULL");
        });
        b.Entity<TsAttempt>(e =>
        {
            e.Property(x => x.Result).HasMaxLength(20); e.Property(x => x.Note).HasMaxLength(1000);
            e.Property(x => x.Amount).HasPrecision(18, 2); e.Property(x => x.Product).HasMaxLength(200);
            e.HasIndex(x => x.ContactId); e.HasIndex(x => x.CreatedAt);
            // báo cáo lọc theo ngày rồi chiến dịch / nhân viên
            e.HasIndex(x => new { x.DayVn, x.CampaignId }); e.HasIndex(x => new { x.AgentId, x.DayVn }); e.HasIndex(x => new { x.CampaignId, x.DayVn });
            e.HasIndex(x => x.CallbackAt).HasFilter("callback_at IS NOT NULL");
        });
        b.Entity<TsDailyStat>(e =>
        {
            e.HasKey(x => new { x.Day, x.CampaignId, x.AgentId });
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.HasIndex(x => new { x.CampaignId, x.Day }); e.HasIndex(x => new { x.AgentId, x.Day });
        });
        b.Entity<TsDnc>(e =>
        {
            e.Property(x => x.Phone).HasMaxLength(40); e.Property(x => x.PhoneTail).HasMaxLength(12); e.HasIndex(x => x.PhoneTail).IsUnique();
            e.Property(x => x.Reason).HasMaxLength(200);
        });

        // snake_case cho mọi cột + thời gian không múi giờ (UTC naive như bản Python)
        foreach (var et in b.Model.GetEntityTypes())
        {
            foreach (var p in et.GetProperties())
            {
                p.SetColumnName(Snake(p.Name));
                if (p.ClrType == typeof(DateTime) || p.ClrType == typeof(DateTime?))
                    p.SetColumnType("timestamp without time zone");
            }
            foreach (var k in et.GetKeys()) k.SetName("pk_" + et.GetTableName());
            foreach (var ix in et.GetIndexes())
                ix.SetDatabaseName("ix_" + et.GetTableName() + "_" + string.Join("_", ix.Properties.Select(p => Snake(p.Name))));
        }
    }
}
