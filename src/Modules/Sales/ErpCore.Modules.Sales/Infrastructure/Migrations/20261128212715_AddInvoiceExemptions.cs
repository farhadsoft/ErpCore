using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Sales.Infrastructure.Migrations
{
    /// <summary>
    /// Q14 and Q19 on the posted document: the exempt-sales net and the basis that explains it, and the retention date set at
    /// posting. All three are nullable so existing rows (drafts and already posted documents) need no rewrite; the app role already
    /// has its grant on the table, so no RLS line changes here.
    /// </summary>
    internal partial class AddInvoiceExemptions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "exempt_amount",
                schema: "sales",
                table: "invoices",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "exemption_basis",
                schema: "sales",
                table: "invoices",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "retention_until",
                schema: "sales",
                table: "invoices",
                type: "date",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "exempt_amount",
                schema: "sales",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "exemption_basis",
                schema: "sales",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "retention_until",
                schema: "sales",
                table: "invoices");
        }
    }
}
