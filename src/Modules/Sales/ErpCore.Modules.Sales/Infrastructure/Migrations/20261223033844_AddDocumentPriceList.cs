using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Sales.Infrastructure.Migrations
{
    /// <summary>
    /// Orders and invoices remember the price list their prices came from (GH #841). Nullable, no backfill: a posted invoice is
    /// immutable (sales.guard_invoice) and the list of an older document is unknown, so both stay blank. No foreign key: the list
    /// belongs to the catalog's schema, and the service checks it on save. No new table, so row-level security is unchanged (the
    /// columns sit on RLS-protected tables). Rolling back drops both columns and with them every saved list; prices stay.
    /// </summary>
    internal partial class AddDocumentPriceList : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "price_list_id",
                schema: "sales",
                table: "orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "price_list_id",
                schema: "sales",
                table: "invoices",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "price_list_id",
                schema: "sales",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "price_list_id",
                schema: "sales",
                table: "invoices");
        }
    }
}
