using ErpCore.Modules.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// Companies that already exist get the starter role "Price editor": only the right to change prices and discounts on sales
    /// documents (decision 36). Nobody is moved into it and no other role changes. New companies get it from <c>StarterRoles</c>.
    /// Attributes-only, like <see cref="GrantReportingPermissions"/>.
    /// </summary>
    [DbContext(typeof(IdentityDbContext))]
    [Migration("20261229150000_AddPriceEditorRole")]
    internal partial class AddPriceEditorRole : Migration
    {
        private const string Role = "Price editor";

        private static readonly string[] Permissions = ["sales.price.edit"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.AddRole(this, Role, Permissions);

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            migrationBuilder.RemoveUnusedRole(this, Role, Permissions);
    }
}
