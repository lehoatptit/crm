using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Omini.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class FanpageGroupPost : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "group_id",
                schema: "social",
                table: "page_posts",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_page_posts_group_id",
                schema: "social",
                table: "page_posts",
                column: "group_id",
                filter: "group_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_page_posts_group_id",
                schema: "social",
                table: "page_posts");

            migrationBuilder.DropColumn(
                name: "group_id",
                schema: "social",
                table: "page_posts");
        }
    }
}
