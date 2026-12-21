using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// Parties became a module permission instead of riding on <c>metadata.records.*</c>. Accountant and Sales keep reading and
    /// writing customers and suppliers; Warehouse reads them; a company that renamed or edited its roles is not touched, because only
    /// the starter names are matched.
    /// </summary>
    internal partial class GrantPartiesPermissions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                INSERT INTO identity.tenant_role_permissions (tenant_id, role_id, permission)
                SELECT tenant_id, id, p.permission
                  FROM identity.tenant_roles r
                 CROSS JOIN (VALUES ('parties.read'), ('parties.write')) AS p(permission)
                 WHERE r.name IN ('Accountant', 'Sales')
                ON CONFLICT (role_id, permission) DO NOTHING;

                INSERT INTO identity.tenant_role_permissions (tenant_id, role_id, permission)
                SELECT tenant_id, id, 'parties.read'
                  FROM identity.tenant_roles
                 WHERE name = 'Warehouse'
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
                   AND p.permission IN ('parties.read', 'parties.write')
                   AND r.name IN ('Accountant', 'Sales', 'Warehouse');
                """);
        }
    }
}
