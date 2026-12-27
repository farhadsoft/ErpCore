using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Payments.Infrastructure.Migrations;

/// <summary>
/// Lets <c>payments.money_out</c> hold a payment to a supplier, and keeps what the company owed its suppliers on its start date (plan
/// money out, PR 5). Every row written before names no supplier.
///
/// The link of an undo to its original does not cover the supplier: null for every other kind, it would switch that link off. A second
/// link does, and holds exactly for the rows that name one.
/// </summary>
internal partial class AddSupplierPayments : Migration
{
    // The rows are accounting records and the ledger has entries that name them; the older tables have no place for them.
    private const string RefuseDownWithRows = """
        DO $guard$
        BEGIN
          IF EXISTS (SELECT 1 FROM payments.money_out WHERE kind = 'supplier') OR EXISTS (SELECT 1 FROM payments.supplier_opening_debts) THEN
            RAISE EXCEPTION 'AddSupplierPayments cannot be reverted: a payment or an opening debt to a supplier is recorded'
              USING ERRCODE = 'restrict_violation';
          END IF;
        END;
        $guard$;
        """;

    private const string AddSupplierLink = """
        ALTER TABLE payments.money_out ADD CONSTRAINT fk_money_out_reverses_supplier
          FOREIGN KEY (tenant_id, reverses_id, supplier_id)
          REFERENCES payments.money_out (tenant_id, id, supplier_id)
          ON DELETE NO ACTION ON UPDATE NO ACTION;
        """;

    // SQL, not the EF model, for the reason AddRefundReversal gives: mapped, the column would appear as 0 in every audit row.
    private const string AddNegatedAmount =
        "ALTER TABLE payments.supplier_opening_debts ADD COLUMN negated_amount numeric(18,2) GENERATED ALWAYS AS (-amount) STORED;";

    private const string AddDebtLink = """
        ALTER TABLE payments.supplier_opening_debts ADD CONSTRAINT fk_supplier_opening_debts_reverses
          FOREIGN KEY (tenant_id, reverses_debt_id, supplier_id, entry_date, currency, negated_amount)
          REFERENCES payments.supplier_opening_debts (tenant_id, id, supplier_id, entry_date, currency, amount)
          ON DELETE NO ACTION ON UPDATE NO ACTION;
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_money_out_kind",
            schema: "payments",
            table: "money_out");

        migrationBuilder.DropCheckConstraint(
            name: "ck_money_out_move",
            schema: "payments",
            table: "money_out");

        migrationBuilder.CreateTable(
            name: "supplier_opening_debts",
            schema: "payments",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                supplier_id = table.Column<Guid>(type: "uuid", nullable: false),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                currency = table.Column<string>(type: "character(3)", nullable: false),
                entry_date = table.Column<DateOnly>(type: "date", nullable: false),
                reverses_debt_id = table.Column<Guid>(type: "uuid", nullable: true),
                reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_supplier_opening_debts", x => x.id);
                table.CheckConstraint("ck_supplier_opening_debts_reversal", "(reverses_debt_id IS NULL AND amount > 0 AND reason IS NULL) OR (reverses_debt_id IS NOT NULL AND amount < 0 AND reason IS NOT NULL AND char_length(btrim(reason)) BETWEEN 1 AND 500 AND reason !~ '[\\x01-\\x1f\\x7f-\\x9f]')");
            });

        migrationBuilder.CreateIndex(
            name: "ix_money_out_tenant_supplier",
            schema: "payments",
            table: "money_out",
            columns: new[] { "tenant_id", "supplier_id" },
            filter: "supplier_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ux_money_out_supplier_link",
            schema: "payments",
            table: "money_out",
            columns: new[] { "tenant_id", "id", "supplier_id" },
            unique: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_money_out_kind",
            schema: "payments",
            table: "money_out",
            sql: "kind IN ('expense', 'transfer', 'owner_in', 'owner_out', 'supplier')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_money_out_move",
            schema: "payments",
            table: "money_out",
            sql: "kind = 'expense' OR (category IS NULL AND category_name IS NULL AND (kind = 'supplier') = (supplier_id IS NOT NULL) AND (method = 'cash' OR warehouse_id IS NULL))");

        migrationBuilder.CreateIndex(
            name: "ix_supplier_opening_debts_tenant_supplier",
            schema: "payments",
            table: "supplier_opening_debts",
            columns: new[] { "tenant_id", "supplier_id" });

        migrationBuilder.CreateIndex(
            name: "ux_supplier_opening_debts_link",
            schema: "payments",
            table: "supplier_opening_debts",
            columns: new[] { "tenant_id", "id", "supplier_id", "entry_date", "currency", "amount" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_supplier_opening_debts_one_reversal",
            schema: "payments",
            table: "supplier_opening_debts",
            columns: new[] { "tenant_id", "reverses_debt_id" },
            unique: true);

        migrationBuilder.Sql(AddSupplierLink);
        migrationBuilder.Sql(AddNegatedAmount);
        migrationBuilder.Sql(AddDebtLink);
        migrationBuilder.Sql(RlsSql.EnableFor("payments", "supplier_opening_debts"));
        migrationBuilder.Sql(RlsSql.GrantApp("payments", "supplier_opening_debts", TablePrivileges.AppendOnly));
        migrationBuilder.Sql(RlsSql.PreventMutation("payments", "supplier_opening_debts"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(RefuseDownWithRows);
        migrationBuilder.Sql("ALTER TABLE payments.money_out DROP CONSTRAINT fk_money_out_reverses_supplier;");

        migrationBuilder.DropTable(
            name: "supplier_opening_debts",
            schema: "payments");

        migrationBuilder.DropIndex(
            name: "ix_money_out_tenant_supplier",
            schema: "payments",
            table: "money_out");

        migrationBuilder.DropIndex(
            name: "ux_money_out_supplier_link",
            schema: "payments",
            table: "money_out");

        migrationBuilder.DropCheckConstraint(
            name: "ck_money_out_kind",
            schema: "payments",
            table: "money_out");

        migrationBuilder.DropCheckConstraint(
            name: "ck_money_out_move",
            schema: "payments",
            table: "money_out");

        migrationBuilder.AddCheckConstraint(
            name: "ck_money_out_kind",
            schema: "payments",
            table: "money_out",
            sql: "kind IN ('expense', 'transfer', 'owner_in', 'owner_out')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_money_out_move",
            schema: "payments",
            table: "money_out",
            sql: "kind = 'expense' OR (category IS NULL AND category_name IS NULL AND supplier_id IS NULL AND (method = 'cash' OR warehouse_id IS NULL))");
    }
}
