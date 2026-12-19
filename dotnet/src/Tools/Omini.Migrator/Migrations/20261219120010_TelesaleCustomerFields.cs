using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Omini.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class TelesaleCustomerFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "data",
                schema: "sales",
                table: "contacts",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "external_id",
                schema: "sales",
                table: "contacts",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "phone2",
                schema: "sales",
                table: "contacts",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "code",
                schema: "sales",
                table: "campaigns",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "fields",
                schema: "sales",
                table: "campaigns",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_contacts_external_id",
                schema: "sales",
                table: "contacts",
                column: "external_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_contacts_external_id",
                schema: "sales",
                table: "contacts");

            migrationBuilder.DropColumn(
                name: "data",
                schema: "sales",
                table: "contacts");

            migrationBuilder.DropColumn(
                name: "external_id",
                schema: "sales",
                table: "contacts");

            migrationBuilder.DropColumn(
                name: "phone2",
                schema: "sales",
                table: "contacts");

            migrationBuilder.DropColumn(
                name: "code",
                schema: "sales",
                table: "campaigns");

            migrationBuilder.DropColumn(
                name: "fields",
                schema: "sales",
                table: "campaigns");
        }
    }
}
