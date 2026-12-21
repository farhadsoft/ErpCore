using ErpCore.Modules.Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Inventory.Infrastructure.Migrations
{
    /// <summary>
    /// The movement list filters by product or warehouse and pages by id, and the stock report reads a date range; these are the
    /// covering indexes each read needs. Additive: no table, policy or grant changes.
    /// </summary>
    [DbContext(typeof(InventoryDbContext))]
    [Migration("20261129181000_AddStockMovementReportIndexes")]
    internal partial class AddStockMovementReportIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_tenant_product_id",
                schema: "inventory",
                table: "stock_movements",
                columns: new[] { "tenant_id", "product_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_tenant_warehouse_id",
                schema: "inventory",
                table: "stock_movements",
                columns: new[] { "tenant_id", "warehouse_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_tenant_occurred_at",
                schema: "inventory",
                table: "stock_movements",
                columns: new[] { "tenant_id", "occurred_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_stock_movements_tenant_occurred_at",
                schema: "inventory",
                table: "stock_movements");

            migrationBuilder.DropIndex(
                name: "ix_stock_movements_tenant_warehouse_id",
                schema: "inventory",
                table: "stock_movements");

            migrationBuilder.DropIndex(
                name: "ix_stock_movements_tenant_product_id",
                schema: "inventory",
                table: "stock_movements");
        }
    }
}
