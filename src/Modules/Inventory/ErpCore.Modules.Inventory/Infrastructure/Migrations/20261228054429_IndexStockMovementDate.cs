using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Inventory.Infrastructure.Migrations
{
    /// <summary>
    /// The index the stock report on a past date reads the later movements by, to take them off the balances (ERPCO-729). Only the
    /// index: no column and no row changes.
    /// </summary>
    internal partial class IndexStockMovementDate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_tenant_movement_date",
                schema: "inventory",
                table: "stock_movements",
                columns: new[] { "tenant_id", "movement_date" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_stock_movements_tenant_movement_date",
                schema: "inventory",
                table: "stock_movements");
        }
    }
}
