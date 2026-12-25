using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Inventory.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class AddStockCharacteristic : Migration
    {
        /// <summary>Without the column, goods of two values would be one stock, and no movement would say which it moved.</summary>
        private const string RefuseDownWithValues = """
            DO $guard$
            BEGIN
              IF EXISTS (SELECT 1 FROM inventory.stock_balance_parts WHERE characteristic_id IS NOT NULL)
                 OR EXISTS (SELECT 1 FROM inventory.stock_movements WHERE characteristic_id IS NOT NULL) THEN
                RAISE EXCEPTION 'stock is kept apart by characteristic value; the values of that stock would be lost'
                  USING ERRCODE = 'restrict_violation';
              END IF;
            END;
            $guard$;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_stock_balance_parts_tenant_warehouse_product_state",
                schema: "inventory",
                table: "stock_balance_parts");

            migrationBuilder.AddColumn<Guid>(
                name: "characteristic_id",
                schema: "inventory",
                table: "stock_movements",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "characteristic_id",
                schema: "inventory",
                table: "stock_balance_parts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "use_characteristics",
                schema: "inventory",
                table: "settings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "ux_stock_balance_parts_tenant_warehouse_product_state",
                schema: "inventory",
                table: "stock_balance_parts",
                columns: new[] { "tenant_id", "warehouse_id", "product_id", "characteristic_id", "state_id" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(RefuseDownWithValues);

            migrationBuilder.DropIndex(
                name: "ux_stock_balance_parts_tenant_warehouse_product_state",
                schema: "inventory",
                table: "stock_balance_parts");

            migrationBuilder.DropColumn(
                name: "characteristic_id",
                schema: "inventory",
                table: "stock_movements");

            migrationBuilder.DropColumn(
                name: "characteristic_id",
                schema: "inventory",
                table: "stock_balance_parts");

            migrationBuilder.DropColumn(
                name: "use_characteristics",
                schema: "inventory",
                table: "settings");

            migrationBuilder.CreateIndex(
                name: "ux_stock_balance_parts_tenant_warehouse_product_state",
                schema: "inventory",
                table: "stock_balance_parts",
                columns: new[] { "tenant_id", "warehouse_id", "product_id", "state_id" },
                unique: true);
        }
    }
}
