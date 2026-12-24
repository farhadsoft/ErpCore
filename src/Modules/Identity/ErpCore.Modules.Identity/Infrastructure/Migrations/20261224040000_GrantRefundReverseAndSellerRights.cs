using ErpCore.Modules.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// The starter roles of companies that already exist, for money given back: the Accountant may give it back and undo a wrong record,
    /// a seller may take money, credit a return and give the money back. New companies get the same from <c>StarterRoles</c>, and Admin
    /// holds it through <c>*</c>. Attributes-only, like <see cref="GrantReportingPermissions"/>.
    /// </summary>
    [DbContext(typeof(IdentityDbContext))]
    [Migration("20261224040000_GrantRefundReverseAndSellerRights")]
    internal partial class GrantRefundReverseAndSellerRights : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.GrantPermissions(this, ["Accountant"], ["payments.refund", "payments.reverse"]);
            migrationBuilder.GrantPermissions(this, ["Sales"], ["payments.write", "payments.refund", "sales.credit"]);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RevokePermissions(this, ["Sales"], ["payments.write", "payments.refund", "sales.credit"]);
            migrationBuilder.RevokePermissions(this, ["Accountant"], ["payments.refund", "payments.reverse"]);
        }
    }
}
