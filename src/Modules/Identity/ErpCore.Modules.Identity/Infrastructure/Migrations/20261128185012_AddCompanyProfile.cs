using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// What every document prints for the seller: the registered address, the mailbox and the phone, plus the stored logo. The table
    /// stays global (<c>[TenantGlobal]</c>): a company row is read by id only after a membership check, so it needs no policy.
    /// </summary>
    internal partial class AddCompanyProfile : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "address_line1",
                schema: "identity",
                table: "tenants",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "address_line2",
                schema: "identity",
                table: "tenants",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "city",
                schema: "identity",
                table: "tenants",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "email",
                schema: "identity",
                table: "tenants",
                type: "character varying(254)",
                maxLength: 254,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "logo_content_type",
                schema: "identity",
                table: "tenants",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "logo_path",
                schema: "identity",
                table: "tenants",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "phone",
                schema: "identity",
                table: "tenants",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "postal_code",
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
                name: "address_line1",
                schema: "identity",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "address_line2",
                schema: "identity",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "city",
                schema: "identity",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "email",
                schema: "identity",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "logo_content_type",
                schema: "identity",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "logo_path",
                schema: "identity",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "phone",
                schema: "identity",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "postal_code",
                schema: "identity",
                table: "tenants");
        }
    }
}
