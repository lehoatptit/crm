using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Omini.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class AddVoice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "voice");

            migrationBuilder.CreateTable(
                name: "calls",
                schema: "voice",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    linkedid = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    direction = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    state = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    result = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    phone = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    caller_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    did = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    extension = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    agent_id = table.Column<int>(type: "integer", nullable: true),
                    ringing_exts = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    queue = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    started_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    answered_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ended_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    ring_sec = table.Column<int>(type: "integer", nullable: false),
                    talk_sec = table.Column<int>(type: "integer", nullable: false),
                    recording = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    hangup_cause = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    conversation_id = table.Column<int>(type: "integer", nullable: true),
                    customer_id = table.Column<int>(type: "integer", nullable: true),
                    lead_id = table.Column<int>(type: "integer", nullable: true),
                    created_by = table.Column<int>(type: "integer", nullable: true),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_calls", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "extensions",
                schema: "voice",
                columns: table => new
                {
                    user_id = table.Column<int>(type: "integer", nullable: false),
                    extension = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    sip_password = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    webrtc = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_extensions", x => x.user_id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_calls_agent_id",
                schema: "voice",
                table: "calls",
                column: "agent_id");

            migrationBuilder.CreateIndex(
                name: "ix_calls_conversation_id",
                schema: "voice",
                table: "calls",
                column: "conversation_id");

            migrationBuilder.CreateIndex(
                name: "ix_calls_linkedid",
                schema: "voice",
                table: "calls",
                column: "linkedid",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_calls_phone",
                schema: "voice",
                table: "calls",
                column: "phone");

            migrationBuilder.CreateIndex(
                name: "ix_calls_started_at",
                schema: "voice",
                table: "calls",
                column: "started_at");

            migrationBuilder.CreateIndex(
                name: "ix_calls_state",
                schema: "voice",
                table: "calls",
                column: "state");

            migrationBuilder.CreateIndex(
                name: "ix_calls_updated_at",
                schema: "voice",
                table: "calls",
                column: "updated_at");

            migrationBuilder.CreateIndex(
                name: "ix_extensions_extension",
                schema: "voice",
                table: "extensions",
                column: "extension",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "calls",
                schema: "voice");

            migrationBuilder.DropTable(
                name: "extensions",
                schema: "voice");
        }
    }
}
