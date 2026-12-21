using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// Payments became a module permission. Accountant records and reads payments; Sales reads them, because a salesperson chases the
    /// money but does not book it. A company that renamed or edited its roles is not touched, because only the starter names are matched.
    /// </summary>
    internal partial class GrantPaymentsPermissions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                INSERT INTO identity.tenant_role_permissions (tenant_id, role_id, permission)
                SELECT tenant_id, id, p.permission
                  FROM identity.tenant_roles r
                 CROSS JOIN (VALUES ('payments.read'), ('payments.write')) AS p(permission)
                 WHERE r.name = 'Accountant'
                ON CONFLICT (role_id, permission) DO NOTHING;

                INSERT INTO identity.tenant_role_permissions (tenant_id, role_id, permission)
                SELECT tenant_id, id, 'payments.read'
                  FROM identity.tenant_roles r
                 WHERE r.name = 'Sales'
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
                   AND p.permission IN ('payments.read', 'payments.write')
                   AND r.name IN ('Accountant', 'Sales');
                """);
        }
    }
}
