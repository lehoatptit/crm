using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Omini.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "crm");

            migrationBuilder.EnsureSchema(
                name: "omni");

            migrationBuilder.EnsureSchema(
                name: "social");

            migrationBuilder.EnsureSchema(
                name: "identity");

            migrationBuilder.EnsureSchema(
                name: "system");

            migrationBuilder.EnsureSchema(
                name: "files");

            migrationBuilder.CreateTable(
                name: "activities",
                schema: "crm",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    content = table.Column<string>(type: "text", nullable: false),
                    related_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    related_id = table.Column<int>(type: "integer", nullable: false),
                    user_id = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_activities", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "case_tickets",
                schema: "omni",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    session_id = table.Column<int>(type: "integer", nullable: false),
                    conversation_id = table.Column<int>(type: "integer", nullable: false),
                    channel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    agent_id = table.Column<int>(type: "integer", nullable: true),
                    category = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    result = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    note = table.Column<string>(type: "text", nullable: true),
                    created_by = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    updated_by = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_case_tickets", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "conversation_sessions",
                schema: "omni",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    conversation_id = table.Column<int>(type: "integer", nullable: false),
                    seq = table.Column<int>(type: "integer", nullable: false),
                    code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    channel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    opened_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    opened_by = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    agent_id = table.Column<int>(type: "integer", nullable: true),
                    claimed_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    first_response_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    closed_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    closed_by_id = table.Column<int>(type: "integer", nullable: true),
                    close_reason = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    msgs_in = table.Column<int>(type: "integer", nullable: false),
                    msgs_out = table.Column<int>(type: "integer", nullable: false),
                    transfers = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_conversation_sessions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "conversations",
                schema: "omni",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    channel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    external_user_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    avatar = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: true),
                    customer_id = table.Column<int>(type: "integer", nullable: true),
                    lead_id = table.Column<int>(type: "integer", nullable: true),
                    owner_id = table.Column<int>(type: "integer", nullable: true),
                    last_text = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    last_message_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    unread = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    priority = table.Column<int>(type: "integer", nullable: false),
                    vip = table.Column<bool>(type: "boolean", nullable: false),
                    team_id = table.Column<int>(type: "integer", nullable: true),
                    skill = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    tags = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    assigned_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_owner_id = table.Column<int>(type: "integer", nullable: true),
                    skip_agent_id = table.Column<int>(type: "integer", nullable: true),
                    waiting_since = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    sla_due_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    first_response_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    after_hours_replied_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    subject = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    contact = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    session_id = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_conversations", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "customers",
                schema: "crm",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    phone = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    email = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    company = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    address = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    source = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    tags = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    note = table.Column<string>(type: "text", nullable: true),
                    owner_id = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    vip = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_customers", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "deals",
                schema: "crm",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    customer_id = table.Column<int>(type: "integer", nullable: true),
                    value = table.Column<double>(type: "double precision", nullable: false),
                    stage = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    close_date = table.Column<DateOnly>(type: "date", nullable: true),
                    note = table.Column<string>(type: "text", nullable: true),
                    owner_id = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_deals", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "fb_comments",
                schema: "social",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    fb_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    post_id = table.Column<int>(type: "integer", nullable: false),
                    parent_fb_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    from_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    from_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    message = table.Column<string>(type: "text", nullable: true),
                    attachment = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_time = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    is_page = table.Column<bool>(type: "boolean", nullable: false),
                    status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    assignee_id = table.Column<int>(type: "integer", nullable: true),
                    replied_by = table.Column<int>(type: "integer", nullable: true),
                    replied_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    lead_id = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fb_comments", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "fb_posts",
                schema: "social",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    fb_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    message = table.Column<string>(type: "text", nullable: true),
                    picture = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    permalink = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_time = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    owner_id = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fb_posts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "internal_messages",
                schema: "omni",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    room = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    user_id = table.Column<int>(type: "integer", nullable: false),
                    text = table.Column<string>(type: "text", nullable: false),
                    conversation_id = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_internal_messages", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "internal_reads",
                schema: "omni",
                columns: table => new
                {
                    user_id = table.Column<int>(type: "integer", nullable: false),
                    room = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    last_id = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_internal_reads", x => new { x.user_id, x.room });
                });

            migrationBuilder.CreateTable(
                name: "leads",
                schema: "crm",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    phone = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    email = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    company = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    source = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    need = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    score = table.Column<int>(type: "integer", nullable: true),
                    ai_reason = table.Column<string>(type: "text", nullable: true),
                    owner_id = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_leads", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "messages",
                schema: "omni",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    conversation_id = table.Column<int>(type: "integer", nullable: false),
                    direction = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                    text = table.Column<string>(type: "text", nullable: true),
                    attachments = table.Column<string>(type: "text", nullable: true),
                    external_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    sender_user_id = table.Column<int>(type: "integer", nullable: true),
                    status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    session_id = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_messages", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "presence_logs",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    user_id = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    reason = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    started_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ended_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_presence_logs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "quick_replies",
                schema: "omni",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    shortcut = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    content = table.Column<string>(type: "text", nullable: false),
                    owner_id = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_quick_replies", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "routing_rules",
                schema: "omni",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    channel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    keywords = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    vip_only = table.Column<bool>(type: "boolean", nullable: false),
                    team_id = table.Column<int>(type: "integer", nullable: true),
                    skill = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    priority = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_routing_rules", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "settings",
                schema: "system",
                columns: table => new
                {
                    key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    value = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_settings", x => x.key);
                });

            migrationBuilder.CreateTable(
                name: "surveys",
                schema: "omni",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    token = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    session_id = table.Column<int>(type: "integer", nullable: false),
                    conversation_id = table.Column<int>(type: "integer", nullable: false),
                    channel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    agent_id = table.Column<int>(type: "integer", nullable: true),
                    sent_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    send_status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    send_error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    score = table.Column<int>(type: "integer", nullable: true),
                    comment = table.Column<string>(type: "text", nullable: true),
                    answered_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    answered_via = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_surveys", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "tasks",
                schema: "crm",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    due_date = table.Column<DateOnly>(type: "date", nullable: true),
                    priority = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    done = table.Column<bool>(type: "boolean", nullable: false),
                    related_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    related_id = table.Column<int>(type: "integer", nullable: true),
                    owner_id = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tasks", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "teams",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    overflow_team_id = table.Column<int>(type: "integer", nullable: true),
                    overflow_minutes = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_teams", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "uploads",
                schema: "files",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    token = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    mime = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    size = table.Column<long>(type: "bigint", nullable: false),
                    path = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    source = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    uploaded_by = table.Column<int>(type: "integer", nullable: true),
                    conversation_id = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_uploads", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "users",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    email = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    password_hash = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    accept_chats = table.Column<bool>(type: "boolean", nullable: false),
                    team_id = table.Column<int>(type: "integer", nullable: true),
                    skills = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    max_chats = table.Column<int>(type: "integer", nullable: false),
                    presence = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    presence_reason = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    presence_since = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    presence_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_assigned_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_reply_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_users", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_activities_related_id",
                schema: "crm",
                table: "activities",
                column: "related_id");

            migrationBuilder.CreateIndex(
                name: "ix_activities_related_type",
                schema: "crm",
                table: "activities",
                column: "related_type");

            migrationBuilder.CreateIndex(
                name: "ix_case_tickets_agent_id",
                schema: "omni",
                table: "case_tickets",
                column: "agent_id");

            migrationBuilder.CreateIndex(
                name: "ix_case_tickets_channel",
                schema: "omni",
                table: "case_tickets",
                column: "channel");

            migrationBuilder.CreateIndex(
                name: "ix_case_tickets_code",
                schema: "omni",
                table: "case_tickets",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_case_tickets_conversation_id",
                schema: "omni",
                table: "case_tickets",
                column: "conversation_id");

            migrationBuilder.CreateIndex(
                name: "ix_case_tickets_created_at",
                schema: "omni",
                table: "case_tickets",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_case_tickets_session_id",
                schema: "omni",
                table: "case_tickets",
                column: "session_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_conversation_sessions_agent_id",
                schema: "omni",
                table: "conversation_sessions",
                column: "agent_id");

            migrationBuilder.CreateIndex(
                name: "ix_conversation_sessions_closed_at",
                schema: "omni",
                table: "conversation_sessions",
                column: "closed_at");

            migrationBuilder.CreateIndex(
                name: "ix_conversation_sessions_code",
                schema: "omni",
                table: "conversation_sessions",
                column: "code");

            migrationBuilder.CreateIndex(
                name: "ix_conversation_sessions_conversation_id",
                schema: "omni",
                table: "conversation_sessions",
                column: "conversation_id");

            migrationBuilder.CreateIndex(
                name: "ix_conversation_sessions_opened_at",
                schema: "omni",
                table: "conversation_sessions",
                column: "opened_at");

            migrationBuilder.CreateIndex(
                name: "ix_conversations_channel_external_user_id",
                schema: "omni",
                table: "conversations",
                columns: new[] { "channel", "external_user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_conversations_customer_id",
                schema: "omni",
                table: "conversations",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "ix_conversations_last_message_at",
                schema: "omni",
                table: "conversations",
                column: "last_message_at");

            migrationBuilder.CreateIndex(
                name: "ix_conversations_lead_id",
                schema: "omni",
                table: "conversations",
                column: "lead_id");

            migrationBuilder.CreateIndex(
                name: "ix_conversations_owner_id",
                schema: "omni",
                table: "conversations",
                column: "owner_id");

            migrationBuilder.CreateIndex(
                name: "ix_conversations_session_id",
                schema: "omni",
                table: "conversations",
                column: "session_id");

            migrationBuilder.CreateIndex(
                name: "ix_conversations_status",
                schema: "omni",
                table: "conversations",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "ix_conversations_waiting_since",
                schema: "omni",
                table: "conversations",
                column: "waiting_since");

            migrationBuilder.CreateIndex(
                name: "ix_customers_name",
                schema: "crm",
                table: "customers",
                column: "name");

            migrationBuilder.CreateIndex(
                name: "ix_customers_owner_id",
                schema: "crm",
                table: "customers",
                column: "owner_id");

            migrationBuilder.CreateIndex(
                name: "ix_customers_phone",
                schema: "crm",
                table: "customers",
                column: "phone");

            migrationBuilder.CreateIndex(
                name: "ix_deals_customer_id",
                schema: "crm",
                table: "deals",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "ix_deals_owner_id",
                schema: "crm",
                table: "deals",
                column: "owner_id");

            migrationBuilder.CreateIndex(
                name: "ix_fb_comments_assignee_id",
                schema: "social",
                table: "fb_comments",
                column: "assignee_id");

            migrationBuilder.CreateIndex(
                name: "ix_fb_comments_created_time",
                schema: "social",
                table: "fb_comments",
                column: "created_time");

            migrationBuilder.CreateIndex(
                name: "ix_fb_comments_fb_id",
                schema: "social",
                table: "fb_comments",
                column: "fb_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_fb_comments_parent_fb_id",
                schema: "social",
                table: "fb_comments",
                column: "parent_fb_id");

            migrationBuilder.CreateIndex(
                name: "ix_fb_comments_post_id",
                schema: "social",
                table: "fb_comments",
                column: "post_id");

            migrationBuilder.CreateIndex(
                name: "ix_fb_comments_status",
                schema: "social",
                table: "fb_comments",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "ix_fb_posts_created_time",
                schema: "social",
                table: "fb_posts",
                column: "created_time");

            migrationBuilder.CreateIndex(
                name: "ix_fb_posts_fb_id",
                schema: "social",
                table: "fb_posts",
                column: "fb_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_internal_messages_room",
                schema: "omni",
                table: "internal_messages",
                column: "room");

            migrationBuilder.CreateIndex(
                name: "ix_leads_name",
                schema: "crm",
                table: "leads",
                column: "name");

            migrationBuilder.CreateIndex(
                name: "ix_leads_owner_id",
                schema: "crm",
                table: "leads",
                column: "owner_id");

            migrationBuilder.CreateIndex(
                name: "ix_leads_phone",
                schema: "crm",
                table: "leads",
                column: "phone");

            migrationBuilder.CreateIndex(
                name: "ix_messages_conversation_id",
                schema: "omni",
                table: "messages",
                column: "conversation_id");

            migrationBuilder.CreateIndex(
                name: "ix_messages_created_at",
                schema: "omni",
                table: "messages",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_messages_external_id",
                schema: "omni",
                table: "messages",
                column: "external_id");

            migrationBuilder.CreateIndex(
                name: "ix_messages_session_id",
                schema: "omni",
                table: "messages",
                column: "session_id");

            migrationBuilder.CreateIndex(
                name: "ix_presence_logs_ended_at",
                schema: "identity",
                table: "presence_logs",
                column: "ended_at");

            migrationBuilder.CreateIndex(
                name: "ix_presence_logs_started_at",
                schema: "identity",
                table: "presence_logs",
                column: "started_at");

            migrationBuilder.CreateIndex(
                name: "ix_presence_logs_user_id",
                schema: "identity",
                table: "presence_logs",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_quick_replies_shortcut",
                schema: "omni",
                table: "quick_replies",
                column: "shortcut");

            migrationBuilder.CreateIndex(
                name: "ix_surveys_agent_id",
                schema: "omni",
                table: "surveys",
                column: "agent_id");

            migrationBuilder.CreateIndex(
                name: "ix_surveys_answered_at",
                schema: "omni",
                table: "surveys",
                column: "answered_at");

            migrationBuilder.CreateIndex(
                name: "ix_surveys_conversation_id",
                schema: "omni",
                table: "surveys",
                column: "conversation_id");

            migrationBuilder.CreateIndex(
                name: "ix_surveys_sent_at",
                schema: "omni",
                table: "surveys",
                column: "sent_at");

            migrationBuilder.CreateIndex(
                name: "ix_surveys_session_id",
                schema: "omni",
                table: "surveys",
                column: "session_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_surveys_token",
                schema: "omni",
                table: "surveys",
                column: "token",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_tasks_owner_id",
                schema: "crm",
                table: "tasks",
                column: "owner_id");

            migrationBuilder.CreateIndex(
                name: "ix_tasks_related_type_related_id",
                schema: "crm",
                table: "tasks",
                columns: new[] { "related_type", "related_id" });

            migrationBuilder.CreateIndex(
                name: "ix_uploads_conversation_id",
                schema: "files",
                table: "uploads",
                column: "conversation_id");

            migrationBuilder.CreateIndex(
                name: "ix_uploads_token",
                schema: "files",
                table: "uploads",
                column: "token",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_users_email",
                schema: "identity",
                table: "users",
                column: "email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_users_team_id",
                schema: "identity",
                table: "users",
                column: "team_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "activities",
                schema: "crm");

            migrationBuilder.DropTable(
                name: "case_tickets",
                schema: "omni");

            migrationBuilder.DropTable(
                name: "conversation_sessions",
                schema: "omni");

            migrationBuilder.DropTable(
                name: "conversations",
                schema: "omni");

            migrationBuilder.DropTable(
                name: "customers",
                schema: "crm");

            migrationBuilder.DropTable(
                name: "deals",
                schema: "crm");

            migrationBuilder.DropTable(
                name: "fb_comments",
                schema: "social");

            migrationBuilder.DropTable(
                name: "fb_posts",
                schema: "social");

            migrationBuilder.DropTable(
                name: "internal_messages",
                schema: "omni");

            migrationBuilder.DropTable(
                name: "internal_reads",
                schema: "omni");

            migrationBuilder.DropTable(
                name: "leads",
                schema: "crm");

            migrationBuilder.DropTable(
                name: "messages",
                schema: "omni");

            migrationBuilder.DropTable(
                name: "presence_logs",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "quick_replies",
                schema: "omni");

            migrationBuilder.DropTable(
                name: "routing_rules",
                schema: "omni");

            migrationBuilder.DropTable(
                name: "settings",
                schema: "system");

            migrationBuilder.DropTable(
                name: "surveys",
                schema: "omni");

            migrationBuilder.DropTable(
                name: "tasks",
                schema: "crm");

            migrationBuilder.DropTable(
                name: "teams",
                schema: "identity");

            migrationBuilder.DropTable(
                name: "uploads",
                schema: "files");

            migrationBuilder.DropTable(
                name: "users",
                schema: "identity");
        }
    }
}
