using System;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Sales.Infrastructure.Migrations
{
    /// <summary>
    /// The link between an order and the transfers sent for it. One row per transfer, written in the send's own transaction and
    /// never changed. Rolling back drops the table; the transfer documents stay.
    /// </summary>
    internal partial class AddOrderTransfers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "order_transfers",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_order_transfers", x => x.id);
                    table.ForeignKey(
                        name: "fk_order_transfers_orders_order_id",
                        column: x => x.order_id,
                        principalSchema: "sales",
                        principalTable: "orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_order_transfers_order_id",
                schema: "sales",
                table: "order_transfers",
                column: "order_id");

            migrationBuilder.CreateIndex(
                name: "ux_order_transfers_tenant_document",
                schema: "sales",
                table: "order_transfers",
                columns: new[] { "tenant_id", "document_id" },
                unique: true);

            // Architecture rule 9: tenant_id, policy and grant in the same migration that creates the table. The app role may
            // read and insert only.
            migrationBuilder.Sql(RlsSql.EnableFor("sales", "order_transfers"));
            migrationBuilder.Sql(RlsSql.GrantApp("sales", "order_transfers", TablePrivileges.AppendOnly));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "order_transfers",
                schema: "sales");
        }
    }
}
