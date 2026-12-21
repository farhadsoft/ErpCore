using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// Sales became a module permission. Accountant and Sales read, write and post invoices and orders. Warehouse gets nothing: it
    /// moves the stock, but it neither prices nor reads a sales document. A company that renamed or edited its roles is not touched,
    /// because only the starter names are matched.
    /// </summary>
    internal partial class GrantSalesPermissions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                INSERT INTO identity.tenant_role_permissions (tenant_id, role_id, permission)
                SELECT tenant_id, id, p.permission
                  FROM identity.tenant_roles r
                 CROSS JOIN (VALUES ('sales.read'), ('sales.write'), ('sales.post')) AS p(permission)
                 WHERE r.name IN ('Accountant', 'Sales')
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
                   AND p.permission IN ('sales.read', 'sales.write', 'sales.post')
                   AND r.name IN ('Accountant', 'Sales');
                """);
        }
    }
}
