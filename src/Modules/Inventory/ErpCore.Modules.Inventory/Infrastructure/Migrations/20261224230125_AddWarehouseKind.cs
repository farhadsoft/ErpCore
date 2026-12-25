using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Inventory.Infrastructure.Migrations
{
    /// <summary>
    /// What a warehouse is to the company (ERPCO-490): <c>kind</c>, <c>warehouse</c> or <c>shop</c>, a label. Every existing row
    /// becomes a <c>warehouse</c>.
    /// </summary>
    internal partial class AddWarehouseKind : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "kind",
                schema: "inventory",
                table: "warehouses",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "warehouse");

            migrationBuilder.AddCheckConstraint(
                name: "ck_warehouses_kind",
                schema: "inventory",
                table: "warehouses",
                sql: "kind IN ('warehouse', 'shop')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_warehouses_kind",
                schema: "inventory",
                table: "warehouses");

            migrationBuilder.DropColumn(
                name: "kind",
                schema: "inventory",
                table: "warehouses");
        }
    }
}
