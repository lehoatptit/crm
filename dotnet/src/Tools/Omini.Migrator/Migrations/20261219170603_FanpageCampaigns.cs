using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Omini.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class FanpageCampaigns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "campaign_id",
                schema: "social",
                table: "page_posts",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "theme",
                schema: "social",
                table: "page_posts",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "page_campaigns",
                schema: "social",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    goal = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: true),
                    end_date = table.Column<DateOnly>(type: "date", nullable: true),
                    hashtag = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    assignee_id = table.Column<int>(type: "integer", nullable: true),
                    first_comment = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    plan = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    created_by = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_page_campaigns", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_page_posts_campaign_id",
                schema: "social",
                table: "page_posts",
                column: "campaign_id",
                filter: "campaign_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_page_campaigns_status",
                schema: "social",
                table: "page_campaigns",
                column: "status");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "page_campaigns",
                schema: "social");

            migrationBuilder.DropIndex(
                name: "ix_page_posts_campaign_id",
                schema: "social",
                table: "page_posts");

            migrationBuilder.DropColumn(
                name: "campaign_id",
                schema: "social",
                table: "page_posts");

            migrationBuilder.DropColumn(
                name: "theme",
                schema: "social",
                table: "page_posts");
        }
    }
}
