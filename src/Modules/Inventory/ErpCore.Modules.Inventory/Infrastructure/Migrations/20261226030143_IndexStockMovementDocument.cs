using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Inventory.Infrastructure.Migrations
{
    /// <summary>
    /// The index a document's own movements are read by (ERPCO-452, GH #804): its page, the journal's line counts and what is left of a
    /// transfer. Only the index: no column and no row changes.
    /// </summary>
    internal partial class IndexStockMovementDocument : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_tenant_document_id",
                schema: "inventory",
                table: "stock_movements",
                columns: new[] { "tenant_id", "document_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_stock_movements_tenant_document_id",
                schema: "inventory",
                table: "stock_movements");
        }
    }
}
