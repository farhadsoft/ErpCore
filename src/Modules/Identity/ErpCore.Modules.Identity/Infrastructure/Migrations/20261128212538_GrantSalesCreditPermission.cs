using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// Credit notes became their own permission (Q16-B): the Accountant issues them, the Sales role keeps invoices. Admin holds
    /// <c>*</c>. A company that renamed or edited its roles is not touched, because only the starter name is matched.
    /// </summary>
    internal partial class GrantSalesCreditPermission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                INSERT INTO identity.tenant_role_permissions (tenant_id, role_id, permission)
                SELECT tenant_id, id, 'sales.credit'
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
                   AND p.permission = 'sales.credit'
                   AND r.name = 'Accountant';
                """);
        }
    }
}
