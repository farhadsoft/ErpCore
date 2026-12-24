using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Inventory.Infrastructure.Migrations;

/// <summary>
/// Opening stock: the document kind <c>opening</c>, and the three columns a later cancel writes. They are set together, only on an
/// opening document (the check), and once set they never change (the guard trigger, for every role).
/// </summary>
[DbContext(typeof(InventoryDbContext))]
[Migration("20261222180000_AddOpeningStock")]
internal class AddOpeningStock : Migration
{
    private const string KindCheck = "ck_stock_documents_kind";

    private const string CancelCheck = "ck_stock_documents_cancel";

    // The whole function again, with the cancel columns added: CREATE OR REPLACE keeps the trigger that calls it.
    private const string GuardDocuments = """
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

    // The body AddStockDocuments left, for Down.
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
          END IF;
          RETURN NEW;
        END;
        $function$;
        """;

    // An opening document is a record with a number: reverting would leave a kind the older schema refuses and lose what was cancelled.
    private const string RefuseDownWithOpenings = """
        DO $guard$
        BEGIN
          IF EXISTS (SELECT 1 FROM inventory.stock_documents WHERE kind = 'opening') THEN
            RAISE EXCEPTION 'AddOpeningStock cannot be reverted: opening stock documents exist'
              USING ERRCODE = 'restrict_violation';
          END IF;
        END;
        $guard$;
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "cancelled_at",
            schema: "inventory",
            table: "stock_documents",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "cancelled_by",
            schema: "inventory",
            table: "stock_documents",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "reversal_document_id",
            schema: "inventory",
            table: "stock_documents",
            type: "uuid",
            nullable: true);

        migrationBuilder.DropCheckConstraint(name: KindCheck, schema: "inventory", table: "stock_documents");
        migrationBuilder.AddCheckConstraint(
            name: KindCheck,
            schema: "inventory",
            table: "stock_documents",
            sql: "kind IN ('receipt', 'issue', 'transfer', 'opening', 'legacy')");
        migrationBuilder.AddCheckConstraint(
            name: CancelCheck,
            schema: "inventory",
            table: "stock_documents",
            sql: "(cancelled_at IS NULL AND cancelled_by IS NULL AND reversal_document_id IS NULL) OR (kind = 'opening' AND cancelled_at IS NOT NULL AND cancelled_by IS NOT NULL AND reversal_document_id IS NOT NULL)");

        migrationBuilder.Sql(GuardDocuments);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(RefuseDownWithOpenings);
        migrationBuilder.Sql(GuardDocumentsBefore);

        migrationBuilder.DropCheckConstraint(name: CancelCheck, schema: "inventory", table: "stock_documents");
        migrationBuilder.DropCheckConstraint(name: KindCheck, schema: "inventory", table: "stock_documents");
        migrationBuilder.AddCheckConstraint(
            name: KindCheck,
            schema: "inventory",
            table: "stock_documents",
            sql: "kind IN ('receipt', 'issue', 'transfer', 'legacy')");

        migrationBuilder.DropColumn(name: "cancelled_at", schema: "inventory", table: "stock_documents");
        migrationBuilder.DropColumn(name: "cancelled_by", schema: "inventory", table: "stock_documents");
        migrationBuilder.DropColumn(name: "reversal_document_id", schema: "inventory", table: "stock_documents");
    }
}
