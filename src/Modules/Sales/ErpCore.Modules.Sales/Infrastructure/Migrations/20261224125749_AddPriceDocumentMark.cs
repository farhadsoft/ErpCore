using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Sales.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class AddPriceDocumentMark : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "price_document_id",
                schema: "sales",
                table: "order_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "price_document_id",
                schema: "sales",
                table: "invoice_lines",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "price_document_id",
                schema: "sales",
                table: "order_lines");

            migrationBuilder.DropColumn(
                name: "price_document_id",
                schema: "sales",
                table: "invoice_lines");
        }
    }
}
