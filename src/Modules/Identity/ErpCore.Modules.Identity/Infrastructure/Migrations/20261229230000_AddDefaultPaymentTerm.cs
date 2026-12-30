using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// The company's payment term (GH #74): a nullable <c>default_payment_term_days</c>, 0 to 365, null meaning the 14 days Sales starts
    /// with. Additive: every existing company keeps null. No grant changes: <c>tenants</c> keeps the runtime role's privileges.
    /// </summary>
    internal partial class AddDefaultPaymentTerm : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "default_payment_term_days",
                schema: "identity",
                table: "tenants",
                type: "integer",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_tenants_default_payment_term_days",
                schema: "identity",
                table: "tenants",
                sql: "default_payment_term_days BETWEEN 0 AND 365");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_tenants_default_payment_term_days",
                schema: "identity",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "default_payment_term_days",
                schema: "identity",
                table: "tenants");
        }
    }
}
