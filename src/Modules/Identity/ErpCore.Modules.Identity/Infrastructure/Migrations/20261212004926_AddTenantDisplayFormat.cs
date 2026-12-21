using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// The company display format (ADR-0012): one nullable <c>jsonb</c> column on the global <c>identity.tenants</c> table.
    /// Additive with no default and no backfill, so every existing company keeps NULL, which means "follow each user's language", today's
    /// behaviour. The table has no <c>tenant_id</c> and no row-level security policy, so no policy changes.
    /// </summary>
    internal partial class AddTenantDisplayFormat : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "display_format",
                schema: "identity",
                table: "tenants",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "display_format",
                schema: "identity",
                table: "tenants");
        }
    }
}
