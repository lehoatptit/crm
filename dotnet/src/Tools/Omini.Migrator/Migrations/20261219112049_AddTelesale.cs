using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Omini.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class AddTelesale : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "sales");

            migrationBuilder.CreateTable(
                name: "attempts",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    campaign_id = table.Column<int>(type: "integer", nullable: false),
                    contact_id = table.Column<int>(type: "integer", nullable: false),
                    agent_id = table.Column<int>(type: "integer", nullable: true),
                    call_id = table.Column<int>(type: "integer", nullable: true),
                    result = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    callback_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    talk_sec = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_attempts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "campaigns",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: true),
                    end_date = table.Column<DateOnly>(type: "date", nullable: true),
                    members = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    script = table.Column<string>(type: "text", nullable: true),
                    max_attempts = table.Column<int>(type: "integer", nullable: false),
                    retry_minutes = table.Column<int>(type: "integer", nullable: false),
                    reclaim_days = table.Column<int>(type: "integer", nullable: false),
                    daily_cap = table.Column<int>(type: "integer", nullable: false),
                    call_from = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: false),
                    call_to = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: false),
                    skip_sunday = table.Column<bool>(type: "boolean", nullable: false),
                    created_by = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_campaigns", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "contacts",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    campaign_id = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    phone = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    phone_tail = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    email = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    info = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    source = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    lead_id = table.Column<int>(type: "integer", nullable: true),
                    customer_id = table.Column<int>(type: "integer", nullable: true),
                    agent_id = table.Column<int>(type: "integer", nullable: true),
                    assigned_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    state = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    last_result = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_call_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    last_call_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    locked_by = table.Column<int>(type: "integer", nullable: true),
                    locked_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_contacts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "dnc",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    phone = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    phone_tail = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    created_by = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dnc", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_attempts_agent_id",
                schema: "sales",
                table: "attempts",
                column: "agent_id");

            migrationBuilder.CreateIndex(
                name: "ix_attempts_campaign_id",
                schema: "sales",
                table: "attempts",
                column: "campaign_id");

            migrationBuilder.CreateIndex(
                name: "ix_attempts_contact_id",
                schema: "sales",
                table: "attempts",
                column: "contact_id");

            migrationBuilder.CreateIndex(
                name: "ix_attempts_created_at",
                schema: "sales",
                table: "attempts",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_campaigns_status",
                schema: "sales",
                table: "campaigns",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "ix_contacts_agent_id",
                schema: "sales",
                table: "contacts",
                column: "agent_id");

            migrationBuilder.CreateIndex(
                name: "ix_contacts_campaign_id_phone_tail",
                schema: "sales",
                table: "contacts",
                columns: new[] { "campaign_id", "phone_tail" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_contacts_campaign_id_state",
                schema: "sales",
                table: "contacts",
                columns: new[] { "campaign_id", "state" });

            migrationBuilder.CreateIndex(
                name: "ix_contacts_locked_by",
                schema: "sales",
                table: "contacts",
                column: "locked_by");

            migrationBuilder.CreateIndex(
                name: "ix_contacts_next_call_at",
                schema: "sales",
                table: "contacts",
                column: "next_call_at");

            migrationBuilder.CreateIndex(
                name: "ix_dnc_phone_tail",
                schema: "sales",
                table: "dnc",
                column: "phone_tail",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "attempts",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "campaigns",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "contacts",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "dnc",
                schema: "sales");
        }
    }
}
