using ErpCore.Modules.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// Gives <c>inventory.transfer.receive</c> to the Sales and Warehouse roles of companies that already exist. New companies get it
    /// from <c>StarterRoles</c>; Admin holds it through <c>*</c>. The standard roles are found by name, which is all a starter role
    /// is: a company's own role called Sales or Warehouse gets the right too, and a standard role that was renamed does not.
    /// Attributes-only, like <see cref="GrantReportingPermissions"/>.
    /// </summary>
    [DbContext(typeof(IdentityDbContext))]
    [Migration("20261224160000_GrantTransferReceive")]
    internal partial class GrantTransferReceive : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.GrantPermissions(this, ["Sales", "Warehouse"], ["inventory.transfer.receive"]);

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            migrationBuilder.RevokePermissions(this, ["Sales", "Warehouse"], ["inventory.transfer.receive"]);
    }
}
