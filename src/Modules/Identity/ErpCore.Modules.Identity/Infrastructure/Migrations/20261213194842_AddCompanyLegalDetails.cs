using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// The company legal details (PR 1): IBAN, a second tax number and the legal form as nullable text, and <c>issue_eqaime</c>
    /// as a boolean that defaults to true. Additive: every existing company gets NULL text and true, which is today's behaviour. The
    /// table is global (no <c>tenant_id</c>, no row-level security policy), so no policy changes.
    /// </summary>
    internal partial class AddCompanyLegalDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "iban",
                schema: "identity",
                table: "tenants",
                type: "character varying(34)",
                maxLength: 34,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "issue_eqaime",
                schema: "identity",
                table: "tenants",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "legal_form",
                schema: "identity",
                table: "tenants",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "second_tax_id",
                schema: "identity",
                table: "tenants",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "iban",
                schema: "identity",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "issue_eqaime",
                schema: "identity",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "legal_form",
                schema: "identity",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "second_tax_id",
                schema: "identity",
                table: "tenants");
        }
    }
}
