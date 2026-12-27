using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Payments.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class AddPaymentsDateIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_payments_tenant_date",
                schema: "payments",
                table: "payments",
                columns: new[] { "tenant_id", "payment_date", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_payments_tenant_date",
                schema: "payments",
                table: "payments");
        }
    }
}
