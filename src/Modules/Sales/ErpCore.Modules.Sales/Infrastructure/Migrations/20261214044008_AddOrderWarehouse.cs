using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Sales.Infrastructure.Migrations
{
    /// <summary>
    /// A sales order may name the warehouse its goods are reserved in. Nullable, no backfill: existing orders have none and
    /// reserve on the stock report's "No warehouse" line. No new table, so row-level security is unchanged (the column sits on an
    /// RLS-protected table). Rolling back drops the column and with it every order's warehouse.
    /// </summary>
    internal partial class AddOrderWarehouse : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "warehouse_id",
                schema: "sales",
                table: "orders",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "warehouse_id",
                schema: "sales",
                table: "orders");
        }
    }
}
