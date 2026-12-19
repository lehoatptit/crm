using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Omini.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class FacebookRealtimeReactions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "reaction_at",
                schema: "omni",
                table: "messages",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "reactions",
                schema: "omni",
                table: "messages",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "reaction_changed_at",
                schema: "social",
                table: "fb_comments",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_messages_reaction_at",
                schema: "omni",
                table: "messages",
                column: "reaction_at",
                filter: "reaction_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_fb_comments_reaction_changed_at",
                schema: "social",
                table: "fb_comments",
                column: "reaction_changed_at",
                filter: "reaction_changed_at IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_messages_reaction_at",
                schema: "omni",
                table: "messages");

            migrationBuilder.DropIndex(
                name: "ix_fb_comments_reaction_changed_at",
                schema: "social",
                table: "fb_comments");

            migrationBuilder.DropColumn(
                name: "reaction_at",
                schema: "omni",
                table: "messages");

            migrationBuilder.DropColumn(
                name: "reactions",
                schema: "omni",
                table: "messages");

            migrationBuilder.DropColumn(
                name: "reaction_changed_at",
                schema: "social",
                table: "fb_comments");
        }
    }
}
