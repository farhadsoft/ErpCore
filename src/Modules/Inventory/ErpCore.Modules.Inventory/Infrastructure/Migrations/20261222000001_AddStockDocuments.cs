using System;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Inventory.Infrastructure.Migrations;

/// <summary>
/// The headers of stock documents (GH #772): the table <c>inventory.stock_documents</c>, a number and a date on a stock count, the two
/// triggers that keep a posted number, and one header for every receipt, issue and transfer posted before. Those get no number: a number
/// is given at posting, never afterwards. The backfill runs as the migration role, which bypasses row-level security, so every header
/// takes its company from its movements. Movements that belong to Sales get no header; their document is the invoice.
/// </summary>
[DbContext(typeof(InventoryDbContext))]
[Migration("20261222000001_AddStockDocuments")]
internal class AddStockDocuments : Migration
{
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
          END IF;
          RETURN NEW;
        END;
        $function$;
        CREATE TRIGGER guard_stock_documents BEFORE UPDATE OR DELETE ON "inventory"."stock_documents"
          FOR EACH ROW EXECUTE FUNCTION "inventory".guard_stock_documents();
        """;

    private const string GuardCountNumber = """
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
        CREATE TRIGGER guard_stock_count_number BEFORE UPDATE ON "inventory"."stock_counts"
          FOR EACH ROW EXECUTE FUNCTION "inventory".guard_stock_count_number();
        """;

    // A count's adjustments are skipped: the count is their document. PostgreSQL 17 has no min(uuid), hence the text casts.
    private const string Backfill = """
        INSERT INTO inventory.stock_documents
          (id, tenant_id, kind, status, number, document_date, warehouse_id, target_warehouse_id, comment, deletion_marked,
           created_by, created_at, posted_by, posted_at)
        SELECT document_id, tenant_id, kind, 'posted', NULL, (occurred_at AT TIME ZONE 'UTC')::date,
               (CASE WHEN kind = 'transfer' THEN source ELSE first_warehouse END)::uuid,
               (CASE WHEN kind = 'transfer' THEN target END)::uuid,
               NULL, false, actor::uuid, occurred_at, actor::uuid, occurred_at
          FROM (
            SELECT tenant_id, document_id, occurred_at, first_warehouse, source, target, actor,
                   CASE
                     WHEN all_receipt THEN 'receipt'
                     WHEN all_issue THEN 'issue'
                     WHEN all_transfer AND sources = 1 AND targets = 1 AND source <> target AND net = 0 THEN 'transfer'
                     ELSE 'legacy'
                   END AS kind
              FROM (
                SELECT tenant_id, document_id,
                       min(occurred_at) AS occurred_at,
                       min(created_by::text) AS actor,
                       min(warehouse_id::text) AS first_warehouse,
                       min(warehouse_id::text) FILTER (WHERE quantity < 0) AS source,
                       min(warehouse_id::text) FILTER (WHERE quantity > 0) AS target,
                       count(DISTINCT warehouse_id) FILTER (WHERE quantity < 0) AS sources,
                       count(DISTINCT warehouse_id) FILTER (WHERE quantity > 0) AS targets,
                       sum(quantity) AS net,
                       bool_and(kind = 'receipt') AS all_receipt,
                       bool_and(kind = 'issue') AS all_issue,
                       bool_and(kind = 'transfer') AS all_transfer,
                       bool_or(kind = 'count_adjustment') AS any_count
                  FROM inventory.stock_movements
                 WHERE source_key IS NULL OR source_key NOT LIKE 'sales:%'
                 GROUP BY tenant_id, document_id
              ) AS documents
             WHERE NOT any_count
          ) AS headers;
        """;

    // An old movement can only be told from a Sales one by its key, so the operator hears how many keys look like Sales' but are not.
    private const string ReportUnknownSalesKeys = """
        DO $report$
        DECLARE unknown bigint;
        BEGIN
          SELECT count(*) INTO unknown
            FROM inventory.stock_movements
           WHERE source_key LIKE 'sales:%'
             AND source_key !~* '^sales:(invoice|credit):[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$';
          RAISE NOTICE 'inventory.stock_movements: % movements have a sales: key that is not a sales document; they get no header', unknown;
        END;
        $report$;
        """;

    // Issued numbers are legal records: dropping the columns that hold them would lose them for good, so Down refuses while one exists.
    private const string RefuseDownWithNumbers = """
        DO $guard$
        BEGIN
          IF EXISTS (SELECT 1 FROM inventory.stock_documents WHERE number IS NOT NULL)
            OR EXISTS (SELECT 1 FROM inventory.stock_counts WHERE number IS NOT NULL) THEN
            RAISE EXCEPTION 'AddStockDocuments cannot be reverted: numbers have been issued to stock documents'
              USING ERRCODE = 'restrict_violation';
          END IF;
        END;
        $guard$;
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "stock_documents",
            schema: "inventory",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                document_date = table.Column<DateOnly>(type: "date", nullable: false),
                warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                target_warehouse_id = table.Column<Guid>(type: "uuid", nullable: true),
                comment = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                deletion_marked = table.Column<bool>(type: "boolean", nullable: false),
                created_by = table.Column<Guid>(type: "uuid", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                posted_by = table.Column<Guid>(type: "uuid", nullable: true),
                posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_stock_documents", row => row.id);
                table.CheckConstraint("ck_stock_documents_kind", "kind IN ('receipt', 'issue', 'transfer', 'legacy')");
                table.CheckConstraint("ck_stock_documents_status", "status IN ('draft', 'posted')");
                table.CheckConstraint("ck_stock_documents_draft_number", "status <> 'draft' OR number IS NULL");
            });

        migrationBuilder.CreateIndex(
            name: "ux_stock_documents_tenant_kind_number",
            schema: "inventory",
            table: "stock_documents",
            columns: ["tenant_id", "kind", "number"],
            unique: true,
            filter: "number IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_stock_documents_tenant_kind_date",
            schema: "inventory",
            table: "stock_documents",
            columns: ["tenant_id", "kind", "document_date", "id"]);

        migrationBuilder.Sql(RlsSql.EnableFor("inventory", "stock_documents"));
        migrationBuilder.Sql(RlsSql.GrantApp("inventory", "stock_documents", TablePrivileges.NoDelete));

        migrationBuilder.AddColumn<string>(
            name: "number",
            schema: "inventory",
            table: "stock_counts",
            type: "character varying(40)",
            maxLength: 40,
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "document_date",
            schema: "inventory",
            table: "stock_counts",
            type: "date",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ux_stock_counts_tenant_number",
            schema: "inventory",
            table: "stock_counts",
            columns: ["tenant_id", "number"],
            unique: true,
            filter: "number IS NOT NULL");

        migrationBuilder.Sql(GuardDocuments);
        migrationBuilder.Sql(GuardCountNumber);
        migrationBuilder.Sql(Backfill);
        migrationBuilder.Sql(ReportUnknownSalesKeys);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(RefuseDownWithNumbers);

        migrationBuilder.Sql("""
            DROP TRIGGER guard_stock_count_number ON "inventory"."stock_counts";
            DROP FUNCTION "inventory".guard_stock_count_number();
            """);

        migrationBuilder.DropTable(name: "stock_documents", schema: "inventory");
        migrationBuilder.Sql("DROP FUNCTION \"inventory\".guard_stock_documents();");

        migrationBuilder.DropIndex(name: "ux_stock_counts_tenant_number", schema: "inventory", table: "stock_counts");
        migrationBuilder.DropColumn(name: "number", schema: "inventory", table: "stock_counts");
        migrationBuilder.DropColumn(name: "document_date", schema: "inventory", table: "stock_counts");
    }
}
