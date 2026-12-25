using ErpCore.Modules.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// Companies that already exist get the starter role "Shop manager": what a seller may do, and recording what the own shop spent
    /// today (decision 133). Nobody is moved into it and no other role changes. New companies get it from <c>StarterRoles</c>. The
    /// list is written out, as it was on this day. Attributes-only, like <see cref="GrantReportingPermissions"/>.
    /// </summary>
    [DbContext(typeof(IdentityDbContext))]
    [Migration("20261224230500_AddShopManagerRole")]
    internal partial class AddShopManagerRole : Migration
    {
        private const string Role = "Shop manager";

        private static readonly string[] Permissions =
        [
            "metadata.definitions.read",
            "metadata.records.read",
            "metadata.records.write",
            "parties.read",
            "parties.write",
            "catalog.read",
            "inventory.read",
            "inventory.transfer.receive",
            "sales.read",
            "sales.write",
            "sales.post",
            "sales.send",
            "sales.credit",
            "payments.read",
            "payments.write",
            "payments.refund",
            "reporting.sales",
            "reporting.dashboard",
            "identity.employees.read",
            "payments.shop_expense",
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.AddRole(this, Role, Permissions);

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            migrationBuilder.RemoveUnusedRole(this, Role, Permissions);
    }
}
