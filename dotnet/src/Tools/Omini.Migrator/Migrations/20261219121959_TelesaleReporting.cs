using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Omini.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class TelesaleReporting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_contacts_agent_id",
                schema: "sales",
                table: "contacts");

            migrationBuilder.DropIndex(
                name: "ix_contacts_locked_by",
                schema: "sales",
                table: "contacts");

            migrationBuilder.DropIndex(
                name: "ix_attempts_agent_id",
                schema: "sales",
                table: "attempts");

            migrationBuilder.DropIndex(
                name: "ix_attempts_campaign_id",
                schema: "sales",
                table: "attempts");

            migrationBuilder.AddColumn<decimal>(
                name: "amount",
                schema: "sales",
                table: "attempts",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "attempt_no",
                schema: "sales",
                table: "attempts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "connected",
                schema: "sales",
                table: "attempts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateOnly>(
                name: "day_vn",
                schema: "sales",
                table: "attempts",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            migrationBuilder.AddColumn<short>(
                name: "hour_vn",
                schema: "sales",
                table: "attempts",
                type: "smallint",
                nullable: false,
                defaultValue: (short)0);

            migrationBuilder.AddColumn<string>(
                name: "product",
                schema: "sales",
                table: "attempts",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "daily_stats",
                schema: "sales",
                columns: table => new
                {
                    day = table.Column<DateOnly>(type: "date", nullable: false),
                    campaign_id = table.Column<int>(type: "integer", nullable: false),
                    agent_id = table.Column<int>(type: "integer", nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    connected = table.Column<int>(type: "integer", nullable: false),
                    first_touch = table.Column<int>(type: "integer", nullable: false),
                    noanswer = table.Column<int>(type: "integer", nullable: false),
                    busy = table.Column<int>(type: "integer", nullable: false),
                    wrong = table.Column<int>(type: "integer", nullable: false),
                    callback = table.Column<int>(type: "integer", nullable: false),
                    interested = table.Column<int>(type: "integer", nullable: false),
                    won = table.Column<int>(type: "integer", nullable: false),
                    rejected = table.Column<int>(type: "integer", nullable: false),
                    dnc = table.Column<int>(type: "integer", nullable: false),
                    talk_sec = table.Column<long>(type: "bigint", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_daily_stats", x => new { x.day, x.campaign_id, x.agent_id });
                });

            migrationBuilder.CreateIndex(
                name: "ix_contacts_agent_id_state_next_call_at",
                schema: "sales",
                table: "contacts",
                columns: new[] { "agent_id", "state", "next_call_at" });

            migrationBuilder.CreateIndex(
                name: "ix_contacts_campaign_id_agent_id_state",
                schema: "sales",
                table: "contacts",
                columns: new[] { "campaign_id", "agent_id", "state" });

            migrationBuilder.CreateIndex(
                name: "ix_contacts_locked_by",
                schema: "sales",
                table: "contacts",
                column: "locked_by",
                filter: "locked_by IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_attempts_agent_id_day_vn",
                schema: "sales",
                table: "attempts",
                columns: new[] { "agent_id", "day_vn" });

            migrationBuilder.CreateIndex(
                name: "ix_attempts_callback_at",
                schema: "sales",
                table: "attempts",
                column: "callback_at",
                filter: "callback_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_attempts_campaign_id_day_vn",
                schema: "sales",
                table: "attempts",
                columns: new[] { "campaign_id", "day_vn" });

            migrationBuilder.CreateIndex(
                name: "ix_attempts_day_vn_campaign_id",
                schema: "sales",
                table: "attempts",
                columns: new[] { "day_vn", "campaign_id" });

            migrationBuilder.CreateIndex(
                name: "ix_daily_stats_agent_id_day",
                schema: "sales",
                table: "daily_stats",
                columns: new[] { "agent_id", "day" });

            migrationBuilder.CreateIndex(
                name: "ix_daily_stats_campaign_id_day",
                schema: "sales",
                table: "daily_stats",
                columns: new[] { "campaign_id", "day" });

            // dữ liệu cũ: điền các cột phân tích rồi dựng bảng tổng hợp theo ngày
            migrationBuilder.Sql(@"
UPDATE sales.attempts a SET
  day_vn = (a.created_at + interval '7 hours')::date,
  hour_vn = extract(hour from a.created_at + interval '7 hours')::smallint,
  connected = a.result NOT IN ('noanswer','busy','wrong'),
  attempt_no = r.n
FROM (SELECT id, row_number() OVER (PARTITION BY contact_id ORDER BY id) AS n FROM sales.attempts) r
WHERE r.id = a.id;

INSERT INTO sales.daily_stats (day, campaign_id, agent_id, attempts, connected, first_touch, noanswer, busy, wrong, callback, interested, won, rejected, dnc, talk_sec, amount, updated_at)
SELECT day_vn, campaign_id, coalesce(agent_id, 0), count(*),
  count(*) FILTER (WHERE connected), count(*) FILTER (WHERE attempt_no = 1),
  count(*) FILTER (WHERE result = 'noanswer'), count(*) FILTER (WHERE result = 'busy'), count(*) FILTER (WHERE result = 'wrong'),
  count(*) FILTER (WHERE result = 'callback'), count(*) FILTER (WHERE result = 'interested'), count(*) FILTER (WHERE result = 'won'),
  count(*) FILTER (WHERE result = 'rejected'), count(*) FILTER (WHERE result = 'dnc'),
  coalesce(sum(talk_sec), 0), coalesce(sum(amount), 0), now() AT TIME ZONE 'UTC'
FROM sales.attempts GROUP BY day_vn, campaign_id, coalesce(agent_id, 0)
ON CONFLICT DO NOTHING;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "daily_stats",
                schema: "sales");

            migrationBuilder.DropIndex(
                name: "ix_contacts_agent_id_state_next_call_at",
                schema: "sales",
                table: "contacts");

            migrationBuilder.DropIndex(
                name: "ix_contacts_campaign_id_agent_id_state",
                schema: "sales",
                table: "contacts");

            migrationBuilder.DropIndex(
                name: "ix_contacts_locked_by",
                schema: "sales",
                table: "contacts");

            migrationBuilder.DropIndex(
                name: "ix_attempts_agent_id_day_vn",
                schema: "sales",
                table: "attempts");

            migrationBuilder.DropIndex(
                name: "ix_attempts_callback_at",
                schema: "sales",
                table: "attempts");

            migrationBuilder.DropIndex(
                name: "ix_attempts_campaign_id_day_vn",
                schema: "sales",
                table: "attempts");

            migrationBuilder.DropIndex(
                name: "ix_attempts_day_vn_campaign_id",
                schema: "sales",
                table: "attempts");

            migrationBuilder.DropColumn(
                name: "amount",
                schema: "sales",
                table: "attempts");

            migrationBuilder.DropColumn(
                name: "attempt_no",
                schema: "sales",
                table: "attempts");

            migrationBuilder.DropColumn(
                name: "connected",
                schema: "sales",
                table: "attempts");

            migrationBuilder.DropColumn(
                name: "day_vn",
                schema: "sales",
                table: "attempts");

            migrationBuilder.DropColumn(
                name: "hour_vn",
                schema: "sales",
                table: "attempts");

            migrationBuilder.DropColumn(
                name: "product",
                schema: "sales",
                table: "attempts");

            migrationBuilder.CreateIndex(
                name: "ix_contacts_agent_id",
                schema: "sales",
                table: "contacts",
                column: "agent_id");

            migrationBuilder.CreateIndex(
                name: "ix_contacts_locked_by",
                schema: "sales",
                table: "contacts",
                column: "locked_by");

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
        }
    }
}
