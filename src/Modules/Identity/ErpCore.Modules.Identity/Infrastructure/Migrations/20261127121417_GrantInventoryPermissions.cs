using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// Inventory became a module permission. Everyone reads warehouses and balances; Warehouse posts the movements; Accountant
    /// changes the settings, including whether stock may go negative. Only the starter role names are matched, so a company that
    /// edited its roles keeps its own grants.
    /// </summary>
    internal partial class GrantInventoryPermissions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                INSERT INTO identity.tenant_role_permissions (tenant_id, role_id, permission)
                SELECT tenant_id, id, 'inventory.read'
                  FROM identity.tenant_roles
                 WHERE name IN ('Accountant', 'Sales', 'Warehouse')
                ON CONFLICT (role_id, permission) DO NOTHING;

                INSERT INTO identity.tenant_role_permissions (tenant_id, role_id, permission)
                SELECT tenant_id, id, 'inventory.write'
                  FROM identity.tenant_roles
                 WHERE name = 'Warehouse'
                ON CONFLICT (role_id, permission) DO NOTHING;

                INSERT INTO identity.tenant_role_permissions (tenant_id, role_id, permission)
                SELECT tenant_id, id, 'inventory.settings.manage'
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
                   AND p.permission IN ('inventory.read', 'inventory.write', 'inventory.settings.manage')
                   AND r.name IN ('Accountant', 'Sales', 'Warehouse');
                """);
        }
    }
}
