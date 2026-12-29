using System;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Inventory.Infrastructure.Migrations
{
    /// <summary>
    /// Receipts and transfers saved to go on later (ERPCO-807): the version of a document, 1 on every one there is,
    /// and the typed lines of a draft, a new tenant table under row-level security that is written and cleared.
    /// It writes no row: until now every document was posted in the step that made it.
    /// <c>inventory.guard_stock_documents</c> is replaced by CREATE OR REPLACE, the whole body of 20261226154015_AddReceiptCancel plus one
    /// condition: the version of a posted document cannot change. Down puts the earlier body back.
    /// </summary>
    internal partial class AddStockDocumentDrafts : Migration
    {
        // An older program lists every row of stock_documents as a posted document: Down refuses while a draft is there.
        private const string RefuseDownWithDrafts = """
            DO $guard$
            BEGIN
              IF EXISTS (SELECT 1 FROM inventory.stock_documents WHERE status = 'draft')
                OR EXISTS (SELECT 1 FROM inventory.stock_document_draft_lines) THEN
                RAISE EXCEPTION 'AddStockDocumentDrafts cannot be reverted: receipts or transfers are saved as drafts'
                  USING ERRCODE = 'restrict_violation';
              END IF;
            END;
            $guard$;
            """;

        private const string Guard = """
            CREATE OR REPLACE FUNCTION "inventory".guard_stock_documents() RETURNS trigger
            LANGUAGE plpgsql AS $function$
            BEGIN
              IF TG_OP = 'DELETE' THEN
                IF OLD.status = 'posted' THEN
                  RAISE EXCEPTION '%.%: a posted document cannot be deleted', TG_TABLE_SCHEMA, TG_TABLE_NAME
                    USING ERRCODE = 'restrict_violation';
                END IF;
                RETURN OLD;
              END IF;
              IF OLD.status = 'posted' THEN
                IF NEW.number IS DISTINCT FROM OLD.number THEN
                  RAISE EXCEPTION '%.%: the number of a posted document cannot change', TG_TABLE_SCHEMA, TG_TABLE_NAME
                    USING ERRCODE = 'restrict_violation';
                END IF;
                IF NEW.status IS DISTINCT FROM OLD.status THEN
                  RAISE EXCEPTION '%.%: a posted document stays posted', TG_TABLE_SCHEMA, TG_TABLE_NAME
                    USING ERRCODE = 'restrict_violation';
                END IF;
                IF NEW.kind IS DISTINCT FROM OLD.kind
                  OR NEW.document_date IS DISTINCT FROM OLD.document_date
                  OR NEW.warehouse_id IS DISTINCT FROM OLD.warehouse_id
                  OR NEW.target_warehouse_id IS DISTINCT FROM OLD.target_warehouse_id THEN
                  RAISE EXCEPTION '%.%: the kind, date and warehouses of a posted document cannot change', TG_TABLE_SCHEMA, TG_TABLE_NAME
                    USING ERRCODE = 'restrict_violation';
                END IF;
                IF NEW.id IS DISTINCT FROM OLD.id
                  OR NEW.posted_at IS DISTINCT FROM OLD.posted_at
                  OR NEW.posted_by IS DISTINCT FROM OLD.posted_by
                  OR NEW.created_at IS DISTINCT FROM OLD.created_at
                  OR NEW.created_by IS DISTINCT FROM OLD.created_by
                  OR NEW.version IS DISTINCT FROM OLD.version THEN
                  RAISE EXCEPTION '%.%: the id, the version, the creation and the posting of a posted document cannot change', TG_TABLE_SCHEMA, TG_TABLE_NAME
                    USING ERRCODE = 'restrict_violation';
                END IF;
                IF NEW.employee_id IS DISTINCT FROM OLD.employee_id
                  OR NEW.employee_name IS DISTINCT FROM OLD.employee_name THEN
                  RAISE EXCEPTION '%.%: the employee of a posted document cannot change', TG_TABLE_SCHEMA, TG_TABLE_NAME
                    USING ERRCODE = 'restrict_violation';
                END IF;
                IF NEW.supplier_id IS DISTINCT FROM OLD.supplier_id
                  OR NEW.supplier_name IS DISTINCT FROM OLD.supplier_name
                  OR NEW.supplier_document_number IS DISTINCT FROM OLD.supplier_document_number
                  OR NEW.comment IS DISTINCT FROM OLD.comment THEN
                  RAISE EXCEPTION '%.%: the supplier and the comment of a posted document cannot change', TG_TABLE_SCHEMA, TG_TABLE_NAME
                    USING ERRCODE = 'restrict_violation';
                END IF;
                IF OLD.cancelled_at IS NOT NULL
                  AND (NEW.cancelled_at IS DISTINCT FROM OLD.cancelled_at
                    OR NEW.cancelled_by IS DISTINCT FROM OLD.cancelled_by
                    OR NEW.reversal_document_id IS DISTINCT FROM OLD.reversal_document_id
                    OR NEW.cancelled_employee_id IS DISTINCT FROM OLD.cancelled_employee_id
                    OR NEW.cancelled_employee_name IS DISTINCT FROM OLD.cancelled_employee_name
                    OR (NEW.cancel_reason IS DISTINCT FROM OLD.cancel_reason AND NEW.cancel_reason IS NOT NULL)) THEN
                  RAISE EXCEPTION '%.%: the cancellation of a document cannot change', TG_TABLE_SCHEMA, TG_TABLE_NAME
                    USING ERRCODE = 'restrict_violation';
                END IF;
                IF NEW.source_kind IS DISTINCT FROM OLD.source_kind OR NEW.source_id IS DISTINCT FROM OLD.source_id THEN
                  RAISE EXCEPTION '%.%: what a posted document was posted for cannot change', TG_TABLE_SCHEMA, TG_TABLE_NAME
                    USING ERRCODE = 'restrict_violation';
                END IF;
                IF NEW.transit_state IS DISTINCT FROM OLD.transit_state
                  AND NOT (OLD.transit_state IS NOT DISTINCT FROM 'open' AND NEW.transit_state IS NOT DISTINCT FROM 'closed') THEN
                  RAISE EXCEPTION '%.%: the transit state of a posted document only goes from open to closed', TG_TABLE_SCHEMA, TG_TABLE_NAME
                    USING ERRCODE = 'restrict_violation';
                END IF;
              END IF;
              RETURN NEW;
            END;
            $function$;
            """;

        private const string GuardBefore = """
            CREATE OR REPLACE FUNCTION "inventory".guard_stock_documents() RETURNS trigger
            LANGUAGE plpgsql AS $function$
            BEGIN
              IF TG_OP = 'DELETE' THEN
                IF OLD.status = 'posted' THEN
                  RAISE EXCEPTION '%.%: a posted document cannot be deleted', TG_TABLE_SCHEMA, TG_TABLE_NAME
                    USING ERRCODE = 'restrict_violation';
                END IF;
                RETURN OLD;
              END IF;
              IF OLD.status = 'posted' THEN
                IF NEW.number IS DISTINCT FROM OLD.number THEN
                  RAISE EXCEPTION '%.%: the number of a posted document cannot change', TG_TABLE_SCHEMA, TG_TABLE_NAME
                    USING ERRCODE = 'restrict_violation';
                END IF;
                IF NEW.status IS DISTINCT FROM OLD.status THEN
                  RAISE EXCEPTION '%.%: a posted document stays posted', TG_TABLE_SCHEMA, TG_TABLE_NAME
                    USING ERRCODE = 'restrict_violation';
                END IF;
                IF NEW.kind IS DISTINCT FROM OLD.kind
                  OR NEW.document_date IS DISTINCT FROM OLD.document_date
                  OR NEW.warehouse_id IS DISTINCT FROM OLD.warehouse_id
                  OR NEW.target_warehouse_id IS DISTINCT FROM OLD.target_warehouse_id THEN
                  RAISE EXCEPTION '%.%: the kind, date and warehouses of a posted document cannot change', TG_TABLE_SCHEMA, TG_TABLE_NAME
                    USING ERRCODE = 'restrict_violation';
                END IF;
                IF NEW.id IS DISTINCT FROM OLD.id
                  OR NEW.posted_at IS DISTINCT FROM OLD.posted_at
                  OR NEW.posted_by IS DISTINCT FROM OLD.posted_by
                  OR NEW.created_at IS DISTINCT FROM OLD.created_at
                  OR NEW.created_by IS DISTINCT FROM OLD.created_by THEN
                  RAISE EXCEPTION '%.%: the id, the creation and the posting of a posted document cannot change', TG_TABLE_SCHEMA, TG_TABLE_NAME
                    USING ERRCODE = 'restrict_violation';
                END IF;
                IF NEW.employee_id IS DISTINCT FROM OLD.employee_id
                  OR NEW.employee_name IS DISTINCT FROM OLD.employee_name THEN
                  RAISE EXCEPTION '%.%: the employee of a posted document cannot change', TG_TABLE_SCHEMA, TG_TABLE_NAME
                    USING ERRCODE = 'restrict_violation';
                END IF;
                IF NEW.supplier_id IS DISTINCT FROM OLD.supplier_id
                  OR NEW.supplier_name IS DISTINCT FROM OLD.supplier_name
                  OR NEW.supplier_document_number IS DISTINCT FROM OLD.supplier_document_number
                  OR NEW.comment IS DISTINCT FROM OLD.comment THEN
                  RAISE EXCEPTION '%.%: the supplier and the comment of a posted document cannot change', TG_TABLE_SCHEMA, TG_TABLE_NAME
                    USING ERRCODE = 'restrict_violation';
                END IF;
                IF OLD.cancelled_at IS NOT NULL
                  AND (NEW.cancelled_at IS DISTINCT FROM OLD.cancelled_at
                    OR NEW.cancelled_by IS DISTINCT FROM OLD.cancelled_by
                    OR NEW.reversal_document_id IS DISTINCT FROM OLD.reversal_document_id
                    OR NEW.cancelled_employee_id IS DISTINCT FROM OLD.cancelled_employee_id
                    OR NEW.cancelled_employee_name IS DISTINCT FROM OLD.cancelled_employee_name
                    OR (NEW.cancel_reason IS DISTINCT FROM OLD.cancel_reason AND NEW.cancel_reason IS NOT NULL)) THEN
                  RAISE EXCEPTION '%.%: the cancellation of a document cannot change', TG_TABLE_SCHEMA, TG_TABLE_NAME
                    USING ERRCODE = 'restrict_violation';
                END IF;
                IF NEW.source_kind IS DISTINCT FROM OLD.source_kind OR NEW.source_id IS DISTINCT FROM OLD.source_id THEN
                  RAISE EXCEPTION '%.%: what a posted document was posted for cannot change', TG_TABLE_SCHEMA, TG_TABLE_NAME
                    USING ERRCODE = 'restrict_violation';
                END IF;
                IF NEW.transit_state IS DISTINCT FROM OLD.transit_state
                  AND NOT (OLD.transit_state IS NOT DISTINCT FROM 'open' AND NEW.transit_state IS NOT DISTINCT FROM 'closed') THEN
                  RAISE EXCEPTION '%.%: the transit state of a posted document only goes from open to closed', TG_TABLE_SCHEMA, TG_TABLE_NAME
                    USING ERRCODE = 'restrict_violation';
                END IF;
              END IF;
              RETURN NEW;
            END;
            $function$;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "version",
                schema: "inventory",
                table: "stock_documents",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.Sql(Guard);

            migrationBuilder.CreateTable(
                name: "stock_document_draft_lines",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    unit_cost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    state_id = table.Column<Guid>(type: "uuid", nullable: true),
                    characteristic_id = table.Column<Guid>(type: "uuid", nullable: true),
                    characteristic = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_document_draft_lines", x => x.id);
                    table.CheckConstraint("ck_stock_document_draft_lines_amounts", "(quantity IS NULL OR quantity >= 0) AND (unit_cost IS NULL OR unit_cost >= 0)");
                    table.ForeignKey(
                        name: "fk_stock_document_draft_lines_stock_documents_document_id",
                        column: x => x.document_id,
                        principalSchema: "inventory",
                        principalTable: "stock_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_stock_document_draft_lines_document",
                schema: "inventory",
                table: "stock_document_draft_lines",
                column: "document_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_document_draft_lines_tenant_product",
                schema: "inventory",
                table: "stock_document_draft_lines",
                columns: new[] { "tenant_id", "product_id" });

            migrationBuilder.Sql(RlsSql.EnableFor("inventory", "stock_document_draft_lines"));
            migrationBuilder.Sql(RlsSql.GrantApp("inventory", "stock_document_draft_lines", TablePrivileges.ReadWrite));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(RefuseDownWithDrafts);

            migrationBuilder.DropTable(
                name: "stock_document_draft_lines",
                schema: "inventory");

            migrationBuilder.Sql(GuardBefore);

            migrationBuilder.DropColumn(
                name: "version",
                schema: "inventory",
                table: "stock_documents");
        }
    }
}
