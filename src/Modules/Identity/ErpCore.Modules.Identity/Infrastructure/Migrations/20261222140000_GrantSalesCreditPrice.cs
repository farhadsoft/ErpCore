using ErpCore.Modules.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// Gives <c>sales.credit_price</c> to the Accountant role of companies that already exist; new companies get it from
    /// <c>StarterRoles</c>, and Admin holds it through <c>*</c>. Attributes-only, like <see cref="GrantReportingPermissions"/>.
    /// </summary>
    [DbContext(typeof(IdentityDbContext))]
    [Migration("20261222140000_GrantSalesCreditPrice")]
    internal partial class GrantSalesCreditPrice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.GrantPermissions(this, ["Accountant"], ["sales.credit_price"]);

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            migrationBuilder.RevokePermissions(this, ["Accountant"], ["sales.credit_price"]);
    }
}
