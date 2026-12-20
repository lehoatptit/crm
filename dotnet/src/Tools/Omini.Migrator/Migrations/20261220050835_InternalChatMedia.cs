using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Omini.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class InternalChatMedia : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "attachments",
                schema: "omni",
                table: "internal_messages",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "reaction_at",
                schema: "omni",
                table: "internal_messages",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "reactions",
                schema: "omni",
                table: "internal_messages",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_internal_messages_reaction_at",
                schema: "omni",
                table: "internal_messages",
                column: "reaction_at",
                filter: "reaction_at IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_internal_messages_reaction_at",
                schema: "omni",
                table: "internal_messages");

            migrationBuilder.DropColumn(
                name: "attachments",
                schema: "omni",
                table: "internal_messages");

            migrationBuilder.DropColumn(
                name: "reaction_at",
                schema: "omni",
                table: "internal_messages");

            migrationBuilder.DropColumn(
                name: "reactions",
                schema: "omni",
                table: "internal_messages");
        }
    }
}
