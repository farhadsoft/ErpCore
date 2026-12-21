using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Sales.Infrastructure.Migrations
{
    /// <summary>
    /// A credit note is a return or a price change. Additive: a nullable invoices.credit_kind (null on
    /// invoices and on credit notes posted before the kinds existed, which were all returns; no backfill, because posted rows never
    /// change) and a nullable invoice_lines.new_unit_price (set only on a price-change line). Two CHECKs: only a credit note has a
    /// kind, and a new price is not negative. Adding nullable columns and CHECKs fires no row trigger, so the posted-document guard is
    /// untouched; every existing row is null and passes. RLS and grants are per table and cover the new columns unchanged.
    /// </summary>
    internal partial class AddCreditKind : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "credit_kind",
                schema: "sales",
                table: "invoices",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "new_unit_price",
                schema: "sales",
                table: "invoice_lines",
                type: "numeric(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_invoices_credit_kind",
                schema: "sales",
                table: "invoices",
                sql: "credit_kind IS NULL OR (kind = 'credit_note' AND credit_kind IN ('return', 'price'))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_invoice_lines_new_unit_price",
                schema: "sales",
                table: "invoice_lines",
                sql: "new_unit_price IS NULL OR new_unit_price >= 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_invoices_credit_kind",
                schema: "sales",
                table: "invoices");

            migrationBuilder.DropCheckConstraint(
                name: "ck_invoice_lines_new_unit_price",
                schema: "sales",
                table: "invoice_lines");

            migrationBuilder.DropColumn(
                name: "credit_kind",
                schema: "sales",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "new_unit_price",
                schema: "sales",
                table: "invoice_lines");
        }
    }
}
