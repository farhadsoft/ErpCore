using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// The company's time zone (GH #53): a nullable <c>time_zone</c>, null meaning the country's default, held to the closed list
    /// by a check. Additive: every existing company keeps null, and no stored date changes. No grant changes: <c>tenants</c> keeps
    /// the runtime role's privileges.
    /// </summary>
    internal partial class AddTenantTimeZone : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "time_zone",
                schema: "identity",
                table: "tenants",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_tenants_time_zone",
                schema: "identity",
                table: "tenants",
                sql: "time_zone IN ('Asia/Baku', 'Europe/Kyiv', 'Europe/Warsaw', 'Europe/Berlin', 'UTC')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_tenants_time_zone",
                schema: "identity",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "time_zone",
                schema: "identity",
                table: "tenants");
        }
    }
}
