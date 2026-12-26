using System;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Sales.Infrastructure.Migrations
{
    /// <summary>
    /// What was sold at an order's older price (decision 85), and the mark on an invoice line whose price only the order's money allowed.
    /// No line is marked before this migration, because no released server takes money on an order. Rolling back drops the list and the marks.
    /// </summary>
    internal partial class AddOldPriceSales : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "price_held_by_deposit",
                schema: "sales",
                table: "invoice_lines",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "old_price_sales",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    sold_on = table.Column<DateOnly>(type: "date", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    unit_price = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    discount_percent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    lowest_price = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    deposit = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    posted_by = table.Column<Guid>(type: "uuid", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_old_price_sales", x => x.id);
                    table.ForeignKey(
                        name: "fk_old_price_sales_invoices_invoice_id",
                        column: x => x.invoice_id,
                        principalSchema: "sales",
                        principalTable: "invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_old_price_sales_orders_order_id",
                        column: x => x.order_id,
                        principalSchema: "sales",
                        principalTable: "orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_old_price_sales_invoice_id_line_no",
                schema: "sales",
                table: "old_price_sales",
                columns: new[] { "invoice_id", "line_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_old_price_sales_order_id",
                schema: "sales",
                table: "old_price_sales",
                column: "order_id");

            migrationBuilder.CreateIndex(
                name: "ix_old_price_sales_tenant_id_sold_on",
                schema: "sales",
                table: "old_price_sales",
                columns: new[] { "tenant_id", "sold_on" });

            // Architecture rule 9: tenant_id, policy and grant in the same migration that creates the table. The list is
            // append-only: the app role may read and insert, and the trigger refuses UPDATE, DELETE and TRUNCATE for every role.
            migrationBuilder.Sql(RlsSql.EnableFor("sales", "old_price_sales"));
            migrationBuilder.Sql(RlsSql.GrantApp("sales", "old_price_sales", TablePrivileges.AppendOnly));
            migrationBuilder.Sql(RlsSql.PreventMutation("sales", "old_price_sales"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "old_price_sales",
                schema: "sales");

            migrationBuilder.DropColumn(
                name: "price_held_by_deposit",
                schema: "sales",
                table: "invoice_lines");
        }
    }
}
