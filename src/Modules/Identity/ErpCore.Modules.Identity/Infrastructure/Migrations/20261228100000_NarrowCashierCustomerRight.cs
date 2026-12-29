using ErpCore.Modules.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// The Cashier of companies that already exist adds a new customer and no longer writes customers and suppliers (ERPCO-787):
    /// <c>parties.write</c> is replaced by <c>parties.add_customer</c>. No other role changes. New companies get the same from
    /// <c>StarterRoles</c>. Attributes-only, like <see cref="GrantReportingPermissions"/>.
    /// </summary>
    [DbContext(typeof(IdentityDbContext))]
    [Migration("20261228100000_NarrowCashierCustomerRight")]
    internal partial class NarrowCashierCustomerRight : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.GrantPermissions(this, ["Cashier"], ["parties.add_customer"]);
            migrationBuilder.RevokePermissions(this, ["Cashier"], ["parties.write"]);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.GrantPermissions(this, ["Cashier"], ["parties.write"]);
            migrationBuilder.RevokePermissions(this, ["Cashier"], ["parties.add_customer"]);
        }
    }
}
