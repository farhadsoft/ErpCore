using ErpCore.Modules.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// Gives <c>inventory.cost.read</c> to the Accountant and Warehouse roles of companies that already exist; new companies get it from
    /// <c>StarterRoles</c>, and Admin holds it through <c>*</c>. Attributes-only, like <see cref="GrantReportingPermissions"/>.
    /// </summary>
    [DbContext(typeof(IdentityDbContext))]
    [Migration("20261222120000_GrantInventoryCostRead")]
    internal partial class GrantInventoryCostRead : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.GrantPermissions(this, ["Accountant", "Warehouse"], ["inventory.cost.read"]);

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            migrationBuilder.RevokePermissions(this, ["Accountant", "Warehouse"], ["inventory.cost.read"]);
    }
}
