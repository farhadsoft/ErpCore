using ErpCore.Modules.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// Reporting became a module permission (phase 5). Accountant reads every report and exports them; Sales reads its own report and the
    /// dashboard, which shows the receivables and stock tiles only to a member who may open those reports. A company that renamed or
    /// edited its roles is not touched, because only the starter names are matched.
    ///
    /// The migration is attributes-only rather than a generated Designer: it changes data, not the model, so there is no target model to
    /// snapshot; EF finds it by <see cref="MigrationAttribute"/> like every other.
    /// </summary>
    [DbContext(typeof(IdentityDbContext))]
    [Migration("20261129190000_GrantReportingPermissions")]
    internal partial class GrantReportingPermissions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                INSERT INTO identity.tenant_role_permissions (tenant_id, role_id, permission)
                SELECT tenant_id, id, p.permission
                  FROM identity.tenant_roles r
                 CROSS JOIN (VALUES ('reporting.sales'), ('reporting.stock'), ('reporting.receivables'), ('reporting.dashboard'), ('reporting.export')) AS p(permission)
                 WHERE r.name = 'Accountant'
                ON CONFLICT (role_id, permission) DO NOTHING;

                INSERT INTO identity.tenant_role_permissions (tenant_id, role_id, permission)
                SELECT tenant_id, id, p.permission
                  FROM identity.tenant_roles r
                 CROSS JOIN (VALUES ('reporting.sales'), ('reporting.dashboard')) AS p(permission)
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
                   AND p.permission IN ('reporting.sales', 'reporting.stock', 'reporting.receivables', 'reporting.dashboard', 'reporting.export')
                   AND r.name IN ('Accountant', 'Sales');
                """);
        }
    }
}
