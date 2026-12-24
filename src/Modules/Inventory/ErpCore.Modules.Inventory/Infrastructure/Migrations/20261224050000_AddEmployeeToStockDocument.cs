using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Inventory.Infrastructure.Migrations
{
    /// <summary>
    /// A stock document and a stock count gain the employee who did it (an opening document also the employee who cancelled it) and the name that employee had when it was posted (decision 47,
    /// plan employee-on-document rev 3). Both are nullable with no backfill: an older document has none.
    /// Two guards change, by CREATE OR REPLACE (the triggers stay): <c>inventory.guard_stock_documents</c> now has the whole body of 20261222180000_AddOpeningStock (the cancel block) and also freezes
    /// employee_id and employee_name of a posted document, and <c>inventory.guard_stock_count_number</c> freezes them on a posted count
    /// (a count is posted once its number is set; the posting itself writes them in the same update, while the number is still empty).
    /// No new table, so row-level security is unchanged. Rolling back puts both guards back as they were and drops the columns.
    /// </summary>
    internal partial class AddEmployeeToStockDocument : Migration
    {
        private const string GuardDocumentsWithEmployee = """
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
                IF OLD.cancelled_at IS NOT NULL
                  AND (NEW.cancelled_at IS DISTINCT FROM OLD.cancelled_at
                    OR NEW.cancelled_by IS DISTINCT FROM OLD.cancelled_by
                    OR NEW.reversal_document_id IS DISTINCT FROM OLD.reversal_document_id
                    OR NEW.cancelled_employee_id IS DISTINCT FROM OLD.cancelled_employee_id
                    OR NEW.cancelled_employee_name IS DISTINCT FROM OLD.cancelled_employee_name) THEN
                  RAISE EXCEPTION '%.%: the cancellation of a document cannot change', TG_TABLE_SCHEMA, TG_TABLE_NAME
                    USING ERRCODE = 'restrict_violation';
                END IF;
              END IF;
              RETURN NEW;
            END;
            $function$;
            """;

        private const string GuardDocumentsBefore = """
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
                IF OLD.cancelled_at IS NOT NULL
                  AND (NEW.cancelled_at IS DISTINCT FROM OLD.cancelled_at
                    OR NEW.cancelled_by IS DISTINCT FROM OLD.cancelled_by
                    OR NEW.reversal_document_id IS DISTINCT FROM OLD.reversal_document_id) THEN
                  RAISE EXCEPTION '%.%: the cancellation of a document cannot change', TG_TABLE_SCHEMA, TG_TABLE_NAME
                    USING ERRCODE = 'restrict_violation';
                END IF;
              END IF;
              RETURN NEW;
            END;
            $function$;
            """;

        private const string GuardCountWithEmployee = """
            CREATE OR REPLACE FUNCTION "inventory".guard_stock_count_number() RETURNS trigger
            LANGUAGE plpgsql AS $function$
            BEGIN
              IF OLD.number IS NOT NULL
                AND (NEW.number IS DISTINCT FROM OLD.number OR NEW.document_date IS DISTINCT FROM OLD.document_date) THEN
                RAISE EXCEPTION '%.%: the number and date of a posted count cannot change', TG_TABLE_SCHEMA, TG_TABLE_NAME
                  USING ERRCODE = 'restrict_violation';
              END IF;
              IF OLD.number IS NOT NULL
                AND (NEW.employee_id IS DISTINCT FROM OLD.employee_id OR NEW.employee_name IS DISTINCT FROM OLD.employee_name) THEN
                RAISE EXCEPTION '%.%: the employee of a posted count cannot change', TG_TABLE_SCHEMA, TG_TABLE_NAME
                  USING ERRCODE = 'restrict_violation';
              END IF;
              RETURN NEW;
            END;
            $function$;
            """;

        private const string GuardCountBefore = """
            CREATE OR REPLACE FUNCTION "inventory".guard_stock_count_number() RETURNS trigger
            LANGUAGE plpgsql AS $function$
            BEGIN
              IF OLD.number IS NOT NULL
                AND (NEW.number IS DISTINCT FROM OLD.number OR NEW.document_date IS DISTINCT FROM OLD.document_date) THEN
                RAISE EXCEPTION '%.%: the number and date of a posted count cannot change', TG_TABLE_SCHEMA, TG_TABLE_NAME
                  USING ERRCODE = 'restrict_violation';
              END IF;
              RETURN NEW;
            END;
            $function$;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var table in new[] { "stock_documents", "stock_counts" })
            {
                migrationBuilder.AddColumn<Guid>(
                    name: "employee_id",
                    schema: "inventory",
                    table: table,
                    type: "uuid",
                    nullable: true);

                migrationBuilder.AddColumn<string>(
                    name: "employee_name",
                    schema: "inventory",
                    table: table,
                    type: "character varying(100)",
                    maxLength: 100,
                    nullable: true);
            }

            migrationBuilder.AddColumn<Guid>(
                name: "cancelled_employee_id",
                schema: "inventory",
                table: "stock_documents",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "cancelled_employee_name",
                schema: "inventory",
                table: "stock_documents",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.Sql(GuardDocumentsWithEmployee);
            migrationBuilder.Sql(GuardCountWithEmployee);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(GuardDocumentsBefore);
            migrationBuilder.Sql(GuardCountBefore);

            migrationBuilder.DropColumn(name: "cancelled_employee_id", schema: "inventory", table: "stock_documents");
            migrationBuilder.DropColumn(name: "cancelled_employee_name", schema: "inventory", table: "stock_documents");

            foreach (var table in new[] { "stock_documents", "stock_counts" })
            {
                migrationBuilder.DropColumn(name: "employee_id", schema: "inventory", table: table);
                migrationBuilder.DropColumn(name: "employee_name", schema: "inventory", table: table);
            }
        }
    }
}
