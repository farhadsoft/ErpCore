using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Inventory.Infrastructure.Migrations
{
    /// <summary>
    /// GH #53: the company's calendar date of a stock movement. Old rows stay empty: the table is append-only, and an empty date is
    /// read as the UTC date of <c>occurred_at</c>, which is what their journal entries carry.
    /// </summary>
    internal partial class AddMovementDate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "movement_date",
                schema: "inventory",
                table: "stock_movements",
                type: "date",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "movement_date",
                schema: "inventory",
                table: "stock_movements");
        }
    }
}
