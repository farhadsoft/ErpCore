using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Inventory.Infrastructure.Migrations
{
    /// <summary>
    /// The index a receipt cancel finds the last cost of its products by: the newest incoming movement of a product in a warehouse
    /// (ERPCO-982). Only the index: no column and no row changes. Rolling back drops it.
    /// </summary>
    internal partial class IndexStockMovementLastCost : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_tenant_warehouse_product_incoming",
                schema: "inventory",
                table: "stock_movements",
                columns: new[] { "tenant_id", "warehouse_id", "product_id", "occurred_at", "line_no" },
                descending: new[] { false, false, false, true, true },
                filter: "quantity > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_stock_movements_tenant_warehouse_product_incoming",
                schema: "inventory",
                table: "stock_movements");
        }
    }
}
