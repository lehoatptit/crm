using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Omini.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class FacebookMultiPage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "page_id",
                schema: "social",
                table: "page_posts",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "page_id",
                schema: "social",
                table: "page_campaigns",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "page_id",
                schema: "social",
                table: "fb_posts",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "page_id",
                schema: "omni",
                table: "conversations",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "fb_pages",
                schema: "social",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    page_id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    picture = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    category = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    token = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    is_default = table.Column<bool>(type: "boolean", nullable: false),
                    connected_by = table.Column<int>(type: "integer", nullable: true),
                    checked_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    check_error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fb_pages", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_page_posts_page_id",
                schema: "social",
                table: "page_posts",
                column: "page_id");

            migrationBuilder.CreateIndex(
                name: "ix_fb_posts_page_id",
                schema: "social",
                table: "fb_posts",
                column: "page_id");

            migrationBuilder.CreateIndex(
                name: "ix_fb_pages_page_id",
                schema: "social",
                table: "fb_pages",
                column: "page_id",
                unique: true);

            // Chuyển Page đang cấu hình (một Page) sang bảng nhiều Page, gán Page cho dữ liệu cũ
            migrationBuilder.Sql(@"
INSERT INTO social.fb_pages (page_id, name, token, active, is_default, created_at)
SELECT p.value, 'Fanpage', t.value, true, true, now() AT TIME ZONE 'utc'
FROM system.settings p JOIN system.settings t ON t.key = 'fb_page_token' AND coalesce(t.value, '') <> ''
WHERE p.key = 'fb_page_id' AND coalesce(p.value, '') <> ''
ON CONFLICT (page_id) DO NOTHING;
UPDATE social.fb_posts SET page_id = split_part(fb_id, '_', 1) WHERE page_id IS NULL AND fb_id LIKE '%\_%';
UPDATE social.page_posts SET page_id = (SELECT page_id FROM social.fb_pages WHERE is_default LIMIT 1) WHERE page_id IS NULL;
UPDATE social.page_campaigns SET page_id = (SELECT page_id FROM social.fb_pages WHERE is_default LIMIT 1) WHERE page_id IS NULL;
UPDATE omni.conversations SET page_id = (SELECT page_id FROM social.fb_pages WHERE is_default LIMIT 1) WHERE page_id IS NULL AND channel = 'messenger';
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "fb_pages",
                schema: "social");

            migrationBuilder.DropIndex(
                name: "ix_page_posts_page_id",
                schema: "social",
                table: "page_posts");

            migrationBuilder.DropIndex(
                name: "ix_fb_posts_page_id",
                schema: "social",
                table: "fb_posts");

            migrationBuilder.DropColumn(
                name: "page_id",
                schema: "social",
                table: "page_posts");

            migrationBuilder.DropColumn(
                name: "page_id",
                schema: "social",
                table: "page_campaigns");

            migrationBuilder.DropColumn(
                name: "page_id",
                schema: "social",
                table: "fb_posts");

            migrationBuilder.DropColumn(
                name: "page_id",
                schema: "omni",
                table: "conversations");
        }
    }
}
