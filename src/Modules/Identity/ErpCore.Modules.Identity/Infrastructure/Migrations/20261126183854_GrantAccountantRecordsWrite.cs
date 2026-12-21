using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// An accountant drafts the invoices and records behind them, so the role that already reads and writes business records keeps
    /// writing them under the split permission. Warehouse stays read-only, and a company that renamed or edited its roles is not
    /// touched: only a role still called <c>Accountant</c> gains the permission.
    /// </summary>
    internal partial class GrantAccountantRecordsWrite : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                INSERT INTO identity.tenant_role_permissions (tenant_id, role_id, permission)
                SELECT tenant_id, id, 'metadata.records.write'
                  FROM identity.tenant_roles
                 WHERE name = 'Accountant'
                ON CONFLICT (role_id, permission) DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DELETE FROM identity.tenant_role_permissions p
                 USING identity.tenant_roles r
                 WHERE p.role_id = r.id
                   AND r.name = 'Accountant'
                   AND p.permission = 'metadata.records.write';
                """);
        }
    }
}
