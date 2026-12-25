using System;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Inventory.Infrastructure.Migrations
{
    /// <summary>
    /// A transfer sent and received in two steps (ERPCO-623): where its goods are (<c>transit_state</c>), the company's switch, off for
    /// everyone, and the actions on it with their lines, two new tenant tables under row-level security that only grow. It writes no
    /// row and changes no existing one: a transfer posted before has no state and reads as received.
    /// </summary>
    internal partial class AddTransferReceipts : Migration
    {
        // Goods on the way are in no warehouse, and only these rows say where they are: Down refuses while one could be lost.
        private const string RefuseDownWithTransfersOnTheWay = """
            DO $guard$
            BEGIN
              IF EXISTS (SELECT 1 FROM inventory.stock_transfer_receipts)
                OR EXISTS (SELECT 1 FROM inventory.stock_documents WHERE transit_state = 'open') THEN
                RAISE EXCEPTION 'AddTransferReceipts cannot be reverted: transfers have been received in two steps or are on the way'
                  USING ERRCODE = 'restrict_violation';
              END IF;
            END;
            $guard$;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "transit_state",
                schema: "inventory",
                table: "stock_documents",
                type: "character varying(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "require_transfer_receipt",
                schema: "inventory",
                table: "settings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "stock_transfer_receipts",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    receipt_date = table.Column<DateOnly>(type: "date", nullable: false),
                    recorded_by = table.Column<Guid>(type: "uuid", nullable: true),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                    employee_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_transfer_receipts", x => x.id);
                    table.CheckConstraint("ck_stock_transfer_receipts_kind", "kind IN ('received', 'returned', 'written_off')");
                    table.ForeignKey(
                        name: "fk_stock_transfer_receipts_stock_documents_document_id",
                        column: x => x.document_id,
                        principalSchema: "inventory",
                        principalTable: "stock_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_transfer_receipt_lines",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    receipt_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sent_movement_id = table.Column<Guid>(type: "uuid", nullable: true),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    outcome = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    reason = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_transfer_receipt_lines", x => x.id);
                    table.CheckConstraint("ck_stock_transfer_receipt_lines_amounts", "quantity > 0 AND (sent_movement_id IS NOT NULL OR outcome = 'extra')");
                    table.CheckConstraint("ck_stock_transfer_receipt_lines_outcome", "outcome IN ('good', 'damaged_in', 'damaged_back', 'short', 'extra', 'back_marked', 'back_unmarked', 'lost_open', 'lost_going_back')");
                    table.CheckConstraint("ck_stock_transfer_receipt_lines_reason", "reason IS NULL OR reason IN ('short', 'damaged', 'wrong_goods', 'extra')");
                    table.ForeignKey(
                        name: "fk_stock_transfer_receipt_lines_stock_movements_sent_movement_",
                        column: x => x.sent_movement_id,
                        principalSchema: "inventory",
                        principalTable: "stock_movements",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_transfer_receipt_lines_stock_transfer_receipts_receip",
                        column: x => x.receipt_id,
                        principalSchema: "inventory",
                        principalTable: "stock_transfer_receipts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_stock_documents_tenant_transit",
                schema: "inventory",
                table: "stock_documents",
                columns: new[] { "tenant_id", "transit_state", "id" },
                filter: "transit_state IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_documents_transit",
                schema: "inventory",
                table: "stock_documents",
                sql: "transit_state IS NULL OR (kind = 'transfer' AND transit_state IN ('open', 'closed'))");

            migrationBuilder.CreateIndex(
                name: "ix_stock_transfer_receipt_lines_receipt",
                schema: "inventory",
                table: "stock_transfer_receipt_lines",
                column: "receipt_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_transfer_receipt_lines_sent",
                schema: "inventory",
                table: "stock_transfer_receipt_lines",
                column: "sent_movement_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_transfer_receipts_document",
                schema: "inventory",
                table: "stock_transfer_receipts",
                column: "document_id");

            migrationBuilder.Sql(RlsSql.EnableFor("inventory", "stock_transfer_receipts"));
            migrationBuilder.Sql(RlsSql.GrantApp("inventory", "stock_transfer_receipts", TablePrivileges.AppendOnly));
            migrationBuilder.Sql(RlsSql.PreventMutation("inventory", "stock_transfer_receipts"));

            migrationBuilder.Sql(RlsSql.EnableFor("inventory", "stock_transfer_receipt_lines"));
            migrationBuilder.Sql(RlsSql.GrantApp("inventory", "stock_transfer_receipt_lines", TablePrivileges.AppendOnly));
            migrationBuilder.Sql(RlsSql.PreventMutation("inventory", "stock_transfer_receipt_lines"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(RefuseDownWithTransfersOnTheWay);

            migrationBuilder.DropTable(
                name: "stock_transfer_receipt_lines",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "stock_transfer_receipts",
                schema: "inventory");

            migrationBuilder.DropIndex(
                name: "ix_stock_documents_tenant_transit",
                schema: "inventory",
                table: "stock_documents");

            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_documents_transit",
                schema: "inventory",
                table: "stock_documents");

            migrationBuilder.DropColumn(
                name: "transit_state",
                schema: "inventory",
                table: "stock_documents");

            migrationBuilder.DropColumn(
                name: "require_transfer_receipt",
                schema: "inventory",
                table: "settings");
        }
    }
}
