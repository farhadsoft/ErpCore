using ErpCore.Modules.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// Gives <c>identity.employees.read</c> to the Accountant, Sales and Warehouse roles of companies that already exist: every role
    /// that posts chooses an employee. New companies get it from <c>StarterRoles</c>; Admin holds it, and
    /// <c>identity.employees.manage</c>, through <c>*</c>. Attributes-only, like <see cref="GrantReportingPermissions"/>.
    /// </summary>
    [DbContext(typeof(IdentityDbContext))]
    [Migration("20261223030100_GrantEmployeePermissions")]
    internal partial class GrantEmployeePermissions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.GrantPermissions(this, ["Accountant", "Sales", "Warehouse"], ["identity.employees.read"]);

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            migrationBuilder.RevokePermissions(this, ["Accountant", "Sales", "Warehouse"], ["identity.employees.read"]);
    }
}
