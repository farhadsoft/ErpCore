using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Sales.Infrastructure.Migrations
{
    /// <summary>
    /// An index on the order an invoice was made from: every write on an order and every order read asks for its invoices. It also
    /// reopens the orders that are "invoiced" although their invoices no longer cover them. Until now an order became invoiced once and
    /// a draft lowered or marked for deletion afterwards left it so; from here an order stays open while something is unsold.
    /// </summary>
    /// <remarks>
    /// The update sets no company: it runs as the migrations role, which <c>DatabaseMigrator</c> requires to bypass row-level security.
    /// An order is covered when, product by product, its live invoices hold at least what it asked for, as <c>OrderMatching</c> counts.
    /// The update time stays: the prices were not saved again.
    /// </remarks>
    internal partial class IndexInvoicesByOrder : Migration
    {
        private const string Reopen = """
            UPDATE sales.orders AS o
               SET status = 'draft',
                   invoice_id = (SELECT i.id FROM sales.invoices AS i
                                  WHERE i.order_id = o.id AND i.kind = 'invoice' AND NOT i.deletion_marked
                                  ORDER BY i.id LIMIT 1),
                   version = o.version + 1
             WHERE o.status = 'invoiced'
               AND EXISTS (
                   SELECT 1
                     FROM (SELECT product_id, sum(quantity) AS quantity
                             FROM sales.order_lines WHERE order_id = o.id GROUP BY product_id) AS ordered
                    WHERE ordered.quantity > coalesce((SELECT sum(l.quantity)
                                                         FROM sales.invoice_lines AS l
                                                         JOIN sales.invoices AS i ON i.id = l.invoice_id
                                                        WHERE i.order_id = o.id AND i.kind = 'invoice' AND NOT i.deletion_marked
                                                          AND l.product_id = ordered.product_id), 0));
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_invoices_order_id",
                schema: "sales",
                table: "invoices",
                column: "order_id");

            migrationBuilder.Sql(Reopen);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_invoices_order_id",
                schema: "sales",
                table: "invoices");
        }
    }
}
