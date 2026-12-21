using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// Catalog became a module permission. Accountant and Warehouse read and write products, barcodes and prices; Sales reads them but
    /// does not change the catalog. A company that renamed or edited its roles is not touched, because only the starter names are
    /// matched.
    /// </summary>
    internal partial class GrantCatalogPermissions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                INSERT INTO identity.tenant_role_permissions (tenant_id, role_id, permission)
                SELECT tenant_id, id, p.permission
                  FROM identity.tenant_roles r
                 CROSS JOIN (VALUES ('catalog.read'), ('catalog.write')) AS p(permission)
                 WHERE r.name IN ('Accountant', 'Warehouse')
                ON CONFLICT (role_id, permission) DO NOTHING;

                INSERT INTO identity.tenant_role_permissions (tenant_id, role_id, permission)
                SELECT tenant_id, id, 'catalog.read'
                  FROM identity.tenant_roles
                 WHERE name = 'Sales'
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
                   AND p.permission IN ('catalog.read', 'catalog.write')
                   AND r.name IN ('Accountant', 'Sales', 'Warehouse');
                """);
        }
    }
}
