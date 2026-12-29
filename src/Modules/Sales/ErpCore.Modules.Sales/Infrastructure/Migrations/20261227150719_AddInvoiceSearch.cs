using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Sales.Infrastructure.Migrations
{
    /// <summary>Stored folded text of an invoice's number and buyer, and the index a search reads (ERPCO-733, decision 179).</summary>
    internal partial class AddInvoiceSearch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // One statement, so the table is rewritten once: each stored column added on its own would rewrite it again. A generated
            // column fills itself; a backfill UPDATE would see no rows under the forced row policy, and posted invoices refuse one.
            migrationBuilder.Sql(
                """
                ALTER TABLE sales.invoices
                    ADD COLUMN search_buyer text GENERATED ALWAYS AS (lower(translate(normalize(buyer_name), 'ıİIƏəŞşÇçÖöÜüĞğ', 'iiieessccoouugg'))) STORED,
                    ADD COLUMN search_number text GENERATED ALWAYS AS (lower(translate(normalize(number), 'ıİIƏəŞşÇçÖöÜüĞğ', 'iiieessccoouugg'))) STORED;
                """);

            migrationBuilder.CreateIndex(
                name: "ix_invoices_search",
                schema: "sales",
                table: "invoices",
                columns: new[] { "tenant_id", "id" },
                descending: new[] { false, true })
                .Annotation("Npgsql:IndexInclude", new[] { "kind", "status", "deletion_marked", "warehouse_id", "customer_id", "issue_date", "corrects_invoice_id", "search_number", "search_buyer" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_invoices_search",
                schema: "sales",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "search_buyer",
                schema: "sales",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "search_number",
                schema: "sales",
                table: "invoices");
        }
    }
}
