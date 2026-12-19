using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Omini.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class FbPostVideo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "fb_updated_at",
                schema: "social",
                table: "fb_posts",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "media_type",
                schema: "social",
                table: "fb_posts",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "video_id",
                schema: "social",
                table: "fb_posts",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "fb_updated_at",
                schema: "social",
                table: "fb_posts");

            migrationBuilder.DropColumn(
                name: "media_type",
                schema: "social",
                table: "fb_posts");

            migrationBuilder.DropColumn(
                name: "video_id",
                schema: "social",
                table: "fb_posts");
        }
    }
}
