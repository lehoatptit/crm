using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Omini.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class FbCommentReactions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "attachment_type",
                schema: "social",
                table: "fb_comments",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "page_reaction",
                schema: "social",
                table: "fb_comments",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "reaction_total",
                schema: "social",
                table: "fb_comments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "reactions",
                schema: "social",
                table: "fb_comments",
                type: "character varying(400)",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "reactions_at",
                schema: "social",
                table: "fb_comments",
                type: "timestamp without time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "attachment_type",
                schema: "social",
                table: "fb_comments");

            migrationBuilder.DropColumn(
                name: "page_reaction",
                schema: "social",
                table: "fb_comments");

            migrationBuilder.DropColumn(
                name: "reaction_total",
                schema: "social",
                table: "fb_comments");

            migrationBuilder.DropColumn(
                name: "reactions",
                schema: "social",
                table: "fb_comments");

            migrationBuilder.DropColumn(
                name: "reactions_at",
                schema: "social",
                table: "fb_comments");
        }
    }
}
