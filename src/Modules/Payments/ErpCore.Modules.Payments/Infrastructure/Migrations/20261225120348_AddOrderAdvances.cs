using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Payments.Infrastructure.Migrations;

/// <summary>
/// Money taken in advance on customer orders (decision 80): what was taken and given back, and what of it an invoice used. Nothing writes
/// the second table yet; it is here so that both come under the same rules at once.
///
/// A row is taken back once, by a row of the same company, order, kind, currency and method for exactly the opposite amount (an
/// application: the same order, invoice and currency). The till, the shop, the customer and the employee are copied by the service and are
/// not part of that link: the till may be null, and one null would switch the whole link off.
/// </summary>
internal partial class AddOrderAdvances : Migration
{
    // The rows are accounting records and the ledger has entries that name them, so the tables stay while either holds one.
    private const string RefuseDownWithRows = """
        DO $guard$
        BEGIN
          IF EXISTS (SELECT 1 FROM payments.order_advances) OR EXISTS (SELECT 1 FROM payments.advance_applications) THEN
            RAISE EXCEPTION 'AddOrderAdvances cannot be reverted: money taken on customer orders is recorded'
              USING ERRCODE = 'restrict_violation';
          END IF;
        END;
        $guard$;
        """;

    // SQL, not the EF model, for the reason AddRefundReversal gives: mapped, the column would appear as 0 in every audit row.
    private const string AddNegatedAmounts = """
        ALTER TABLE payments.order_advances ADD COLUMN negated_amount numeric(18,2) GENERATED ALWAYS AS (-amount) STORED;
        ALTER TABLE payments.advance_applications ADD COLUMN negated_amount numeric(18,2) GENERATED ALWAYS AS (-amount) STORED;
        """;

    private const string AddLinks = """
        ALTER TABLE payments.order_advances ADD CONSTRAINT fk_order_advances_reverses
          FOREIGN KEY (tenant_id, reverses_id, order_id, kind, currency, method, negated_amount)
          REFERENCES payments.order_advances (tenant_id, id, order_id, kind, currency, method, amount)
          ON DELETE NO ACTION ON UPDATE NO ACTION;
        ALTER TABLE payments.advance_applications ADD CONSTRAINT fk_advance_applications_reverses
          FOREIGN KEY (tenant_id, reverses_id, order_id, invoice_id, currency, negated_amount)
          REFERENCES payments.advance_applications (tenant_id, id, order_id, invoice_id, currency, amount)
          ON DELETE NO ACTION ON UPDATE NO ACTION;
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "advance_applications",
            schema: "payments",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                order_id = table.Column<Guid>(type: "uuid", nullable: false),
                invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                date = table.Column<DateOnly>(type: "date", nullable: false),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                currency = table.Column<string>(type: "character(3)", nullable: false),
                reverses_id = table.Column<Guid>(type: "uuid", nullable: true),
                reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_advance_applications", x => x.id);
                table.CheckConstraint("ck_advance_applications_reversal", "(reverses_id IS NULL AND amount > 0 AND reason IS NULL) OR (reverses_id IS NOT NULL AND amount < 0 AND reason IS NOT NULL AND char_length(btrim(reason)) BETWEEN 1 AND 500 AND reason !~ '[\\x01-\\x1f\\x7f-\\x9f]')");
            });

        migrationBuilder.CreateTable(
            name: "order_advances",
            schema: "payments",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                order_id = table.Column<Guid>(type: "uuid", nullable: false),
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                order_warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                kind = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                date = table.Column<DateOnly>(type: "date", nullable: false),
                method = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                currency = table.Column<string>(type: "character(3)", nullable: false),
                warehouse_id = table.Column<Guid>(type: "uuid", nullable: true),
                reverses_id = table.Column<Guid>(type: "uuid", nullable: true),
                reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                employee_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_order_advances", x => x.id);
                table.CheckConstraint("ck_order_advances_kind", "kind IN ('received', 'refund')");
                table.CheckConstraint("ck_order_advances_method", "method IN ('cash', 'card', 'bank')");
                table.CheckConstraint("ck_order_advances_reversal", "(reverses_id IS NULL AND amount > 0 AND ((kind = 'received' AND reason IS NULL) OR (kind = 'refund' AND reason IS NOT NULL AND char_length(btrim(reason)) BETWEEN 1 AND 500 AND reason !~ '[\\x01-\\x1f\\x7f-\\x9f]'))) OR (reverses_id IS NOT NULL AND amount < 0 AND reason IS NOT NULL AND char_length(btrim(reason)) BETWEEN 1 AND 500 AND reason !~ '[\\x01-\\x1f\\x7f-\\x9f]')");
            });

        migrationBuilder.CreateIndex(
            name: "ix_advance_applications_tenant_order",
            schema: "payments",
            table: "advance_applications",
            columns: new[] { "tenant_id", "order_id" });

        migrationBuilder.CreateIndex(
            name: "ux_advance_applications_invoice",
            schema: "payments",
            table: "advance_applications",
            columns: new[] { "tenant_id", "invoice_id" },
            unique: true,
            filter: "reverses_id IS NULL");

        migrationBuilder.CreateIndex(
            name: "ux_advance_applications_link",
            schema: "payments",
            table: "advance_applications",
            columns: new[] { "tenant_id", "id", "order_id", "invoice_id", "currency", "amount" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_advance_applications_one_reversal",
            schema: "payments",
            table: "advance_applications",
            columns: new[] { "tenant_id", "reverses_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_order_advances_tenant_date",
            schema: "payments",
            table: "order_advances",
            columns: new[] { "tenant_id", "date" });

        migrationBuilder.CreateIndex(
            name: "ix_order_advances_tenant_order",
            schema: "payments",
            table: "order_advances",
            columns: new[] { "tenant_id", "order_id" });

        migrationBuilder.CreateIndex(
            name: "ux_order_advances_link",
            schema: "payments",
            table: "order_advances",
            columns: new[] { "tenant_id", "id", "order_id", "kind", "currency", "method", "amount" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_order_advances_one_reversal",
            schema: "payments",
            table: "order_advances",
            columns: new[] { "tenant_id", "reverses_id" },
            unique: true);

        migrationBuilder.Sql(AddNegatedAmounts);
        migrationBuilder.Sql(AddLinks);

        // Financial records like a payment: the runtime role may read and append only, and a trigger refuses every mutation for every
        // role, the owner included.
        foreach (var table in new[] { "order_advances", "advance_applications" })
        {
            migrationBuilder.Sql(RlsSql.EnableFor("payments", table));
            migrationBuilder.Sql(RlsSql.GrantApp("payments", table, TablePrivileges.AppendOnly));
            migrationBuilder.Sql(RlsSql.PreventMutation("payments", table));
        }
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(RefuseDownWithRows);

        migrationBuilder.DropTable(
            name: "advance_applications",
            schema: "payments");

        migrationBuilder.DropTable(
            name: "order_advances",
            schema: "payments");
    }
}
