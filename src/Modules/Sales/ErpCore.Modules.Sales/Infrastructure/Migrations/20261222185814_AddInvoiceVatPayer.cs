using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Sales.Infrastructure.Migrations
{
    /// <summary>
    /// GH #89: an invoice stores whether the company was a VAT payer when it was priced, and the database refuses VAT on a non-payer's.
    /// Existing rows default to payer, which every one of them was priced as; adding a column with a default fires no row trigger, so
    /// posted documents are not touched. No new table, so row-level security is unchanged. Rolling back drops the check and the column.
    /// </summary>
    internal partial class AddInvoiceVatPayer : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_vat_payer",
                schema: "sales",
                table: "invoices",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_invoices_non_payer_has_no_vat",
                schema: "sales",
                table: "invoices",
                sql: "is_vat_payer OR vat_amount = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_invoices_non_payer_has_no_vat",
                schema: "sales",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "is_vat_payer",
                schema: "sales",
                table: "invoices");
        }
    }
}
