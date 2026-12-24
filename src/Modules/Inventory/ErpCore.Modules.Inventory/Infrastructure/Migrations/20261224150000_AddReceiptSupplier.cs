using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Inventory.Infrastructure.Migrations
{
    /// <summary>
    /// A goods receipt gains the supplier the goods came from, the supplier's name as it was at posting and the number on the supplier's paper
    /// (GH #81, plan money out PR 1). All are nullable with no backfill; only a receipt may have them, and a supplier always has its name
    /// (<c>ck_stock_documents_supplier</c>). There is no foreign key: the
    /// supplier is in another module's schema and is checked at posting.
    /// The guard <c>inventory.guard_stock_documents</c> is replaced by CREATE OR REPLACE (the trigger stays): the whole body of
    /// 20261224050000_AddEmployeeToStockDocument, and it also freezes supplier_id, supplier_name, supplier_document_number and comment of a posted
    /// document. No new table, so row-level security is unchanged. Rolling back puts the guard back as it was and drops the columns.
    /// </summary>
    internal partial class AddReceiptSupplier : Migration
    {
        private const string GuardWithSupplier = """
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

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "supplier_id",
                schema: "inventory",
                table: "stock_documents",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "supplier_name",
                schema: "inventory",
                table: "stock_documents",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "supplier_document_number",
                schema: "inventory",
                table: "stock_documents",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_documents_supplier",
                schema: "inventory",
                table: "stock_documents",
                sql: "(kind = 'receipt' OR (supplier_id IS NULL AND supplier_document_number IS NULL)) AND (supplier_id IS NULL) = (supplier_name IS NULL)");

            migrationBuilder.CreateIndex(
                name: "ix_stock_documents_tenant_supplier",
                schema: "inventory",
                table: "stock_documents",
                columns: new[] { "tenant_id", "supplier_id" },
                filter: "supplier_id IS NOT NULL");

            migrationBuilder.Sql(GuardWithSupplier);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The guard first: it names the columns that go.
            migrationBuilder.Sql(GuardBefore);

            migrationBuilder.DropIndex(
                name: "ix_stock_documents_tenant_supplier",
                schema: "inventory",
                table: "stock_documents");

            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_documents_supplier",
                schema: "inventory",
                table: "stock_documents");

            migrationBuilder.DropColumn(name: "supplier_id", schema: "inventory", table: "stock_documents");
            migrationBuilder.DropColumn(name: "supplier_name", schema: "inventory", table: "stock_documents");
            migrationBuilder.DropColumn(name: "supplier_document_number", schema: "inventory", table: "stock_documents");
        }
    }
}
