using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Sales.Infrastructure.Migrations
{
    /// <summary>
    /// The series of an order line and of an invoice line, with its text as it was when the invoice line posted (plan 58, part B,
    /// PR C4). All three are nullable: a line written before has none. The tables' row-level security and grants stand.
    /// </summary>
    internal partial class AddSeriesToSalesLines : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "characteristic_id",
                schema: "sales",
                table: "order_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "characteristic_id",
                schema: "sales",
                table: "invoice_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "characteristic_text",
                schema: "sales",
                table: "invoice_lines",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "characteristic_id",
                schema: "sales",
                table: "order_lines");

            migrationBuilder.DropColumn(
                name: "characteristic_id",
                schema: "sales",
                table: "invoice_lines");

            migrationBuilder.DropColumn(
                name: "characteristic_text",
                schema: "sales",
                table: "invoice_lines");
        }
    }
}
