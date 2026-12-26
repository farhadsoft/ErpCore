using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Inventory.Infrastructure.Migrations
{
    /// <summary>
    /// A transfer another module posted says what for (ERPCO-684): <c>source_kind</c> and <c>source_id</c> on stock documents, both empty
    /// on every other document and on every document before this. The guard of posted documents keeps them as they were written:
    /// <c>inventory.guard_stock_documents</c> is replaced by CREATE OR REPLACE, the whole body of 20261225185508_GuardTransitState plus that
    /// one rule. Rolling back puts the earlier body back, then drops the columns.
    /// </summary>
    internal partial class AddTransferSource : Migration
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
            migrationBuilder.AddColumn<Guid>(
                name: "source_id",
                schema: "inventory",
                table: "stock_documents",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "source_kind",
                schema: "inventory",
                table: "stock_documents",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_documents_source",
                schema: "inventory",
                table: "stock_documents",
                sql: "(source_kind IS NULL) = (source_id IS NULL) AND (source_kind IS NULL OR kind = 'transfer')");

            migrationBuilder.Sql(Guard);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(GuardBefore);

            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_documents_source",
                schema: "inventory",
                table: "stock_documents");

            migrationBuilder.DropColumn(
                name: "source_id",
                schema: "inventory",
                table: "stock_documents");

            migrationBuilder.DropColumn(
                name: "source_kind",
                schema: "inventory",
                table: "stock_documents");
        }
    }
}
