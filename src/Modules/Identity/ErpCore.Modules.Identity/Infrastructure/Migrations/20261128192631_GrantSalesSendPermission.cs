using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// Sending became its own permission (Q7-B): Accountant and Sales may send a posted document, Warehouse may not. Admin holds
    /// <c>*</c> and needs no row. A company that renamed or edited its roles is not touched, because only the starter names match.
    /// </summary>
    internal partial class GrantSalesSendPermission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                INSERT INTO identity.tenant_role_permissions (tenant_id, role_id, permission)
                SELECT tenant_id, id, 'sales.send'
                  FROM identity.tenant_roles
                 WHERE name IN ('Accountant', 'Sales')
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
                   AND p.permission = 'sales.send'
                   AND r.name IN ('Accountant', 'Sales');
                """);
        }
    }
}
