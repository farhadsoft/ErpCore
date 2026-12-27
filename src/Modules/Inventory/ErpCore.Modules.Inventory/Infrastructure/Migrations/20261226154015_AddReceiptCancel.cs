using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Inventory.Infrastructure.Migrations
{
    /// <summary>
    /// Cancelling a goods receipt (ERPCO-713): adds <c>cancel_reason</c>, lets the cancel columns be set on kind <c>receipt</c> as well as
    /// <c>opening</c> (check <c>ck_stock_documents_cancel</c> replaced by name) and adds <c>ck_stock_documents_cancel_reason</c>. The reason of a
    /// cancelled document may be erased (it can hold personal data) and never changed: <c>inventory.guard_stock_documents</c> is replaced by
    /// CREATE OR REPLACE, the whole body of 20261225222657_AddTransferSource plus that one condition. Rolling back is refused while a
    /// cancelled receipt exists, since its stock reversal would lose its meaning; it puts the earlier body back.
    /// </summary>
    internal partial class AddReceiptCancel : Migration
    {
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
                    OR NEW.cancelled_employee_name IS DISTINCT FROM OLD.cancelled_employee_name) THEN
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
            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_documents_cancel",
                schema: "inventory",
                table: "stock_documents");

            migrationBuilder.AddColumn<string>(
                name: "cancel_reason",
                schema: "inventory",
                table: "stock_documents",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_documents_cancel",
                schema: "inventory",
                table: "stock_documents",
                sql: "(cancelled_at IS NULL AND cancelled_by IS NULL AND reversal_document_id IS NULL) OR (kind IN ('opening', 'receipt') AND cancelled_at IS NOT NULL AND cancelled_by IS NOT NULL AND reversal_document_id IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_documents_cancel_reason",
                schema: "inventory",
                table: "stock_documents",
                sql: "cancel_reason IS NULL OR (kind = 'receipt' AND cancelled_at IS NOT NULL AND char_length(cancel_reason) BETWEEN 1 AND 500)");

            migrationBuilder.Sql(Guard);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $guard$
                BEGIN
                  IF EXISTS (SELECT 1 FROM "inventory".stock_documents WHERE kind = 'receipt' AND cancelled_at IS NOT NULL) THEN
                    RAISE EXCEPTION 'a cancelled goods receipt exists; the migration AddReceiptCancel cannot be rolled back'
                      USING ERRCODE = 'restrict_violation';
                  END IF;
                END
                $guard$;
                """);

            migrationBuilder.Sql(GuardBefore);

            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_documents_cancel",
                schema: "inventory",
                table: "stock_documents");

            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_documents_cancel_reason",
                schema: "inventory",
                table: "stock_documents");

            migrationBuilder.DropColumn(
                name: "cancel_reason",
                schema: "inventory",
                table: "stock_documents");

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_documents_cancel",
                schema: "inventory",
                table: "stock_documents",
                sql: "(cancelled_at IS NULL AND cancelled_by IS NULL AND reversal_document_id IS NULL) OR (kind = 'opening' AND cancelled_at IS NOT NULL AND cancelled_by IS NOT NULL AND reversal_document_id IS NOT NULL)");
        }
    }
}
