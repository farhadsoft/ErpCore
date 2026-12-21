using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// Ledger became a module permission. Accountant reads and manages the books: the chart, the role overrides, reversals and the
    /// retry of a refused posting. Sales and Warehouse get nothing, because they never see the ledger. A company that renamed or
    /// edited its roles is not touched, because only the starter names are matched.
    /// </summary>
    internal partial class GrantLedgerPermissions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                INSERT INTO identity.tenant_role_permissions (tenant_id, role_id, permission)
                SELECT tenant_id, id, p.permission
                  FROM identity.tenant_roles r
                 CROSS JOIN (VALUES ('ledger.read'), ('ledger.manage')) AS p(permission)
                 WHERE r.name = 'Accountant'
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
                   AND p.permission IN ('ledger.read', 'ledger.manage')
                   AND r.name = 'Accountant';
                """);
        }
    }
}
