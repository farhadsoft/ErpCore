using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Payments.Infrastructure.Migrations;

/// <summary>
/// What customers owed on the day a company starts (ERPCO-683, old debts 4a).
///
/// A debt is taken back once, by a row of the same company, customer, entry date and currency for exactly the opposite amount, so the
/// database itself keeps the reversal on the debt's own date.
/// </summary>
internal partial class AddCustomerOpeningDebts : Migration
{
    // The rows are accounting records and the ledger has entries that name them.
    private const string RefuseDownWithRows = """
        DO $guard$
        BEGIN
          IF EXISTS (SELECT 1 FROM payments.customer_opening_debts) THEN
            RAISE EXCEPTION 'AddCustomerOpeningDebts cannot be reverted: old debts are recorded'
              USING ERRCODE = 'restrict_violation';
          END IF;
        END;
        $guard$;
        """;

    // SQL, not the EF model, for the reason AddRefundReversal gives: mapped, the column would appear as 0 in every audit row.
    private const string AddNegatedAmount =
        "ALTER TABLE payments.customer_opening_debts ADD COLUMN negated_amount numeric(18,2) GENERATED ALWAYS AS (-amount) STORED;";

    private const string AddLink = """
        ALTER TABLE payments.customer_opening_debts ADD CONSTRAINT fk_customer_opening_debts_reverses
          FOREIGN KEY (tenant_id, reverses_debt_id, customer_id, entry_date, currency, negated_amount)
          REFERENCES payments.customer_opening_debts (tenant_id, id, customer_id, entry_date, currency, amount)
          ON DELETE NO ACTION ON UPDATE NO ACTION;
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "customer_opening_debts",
            schema: "payments",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                old_number = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                document_date = table.Column<DateOnly>(type: "date", nullable: false),
                due_date = table.Column<DateOnly>(type: "date", nullable: true),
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
                table.PrimaryKey("pk_customer_opening_debts", x => x.id);
                table.CheckConstraint("ck_customer_opening_debts_dates", "document_date < entry_date AND (due_date IS NULL OR due_date >= document_date)");
                table.CheckConstraint("ck_customer_opening_debts_number", "char_length(old_number) BETWEEN 1 AND 64 AND old_number = btrim(old_number) AND old_number !~ '[\\x01-\\x1f\\x7f-\\x9f]'");
                table.CheckConstraint("ck_customer_opening_debts_reversal", "(reverses_debt_id IS NULL AND amount > 0 AND reason IS NULL) OR (reverses_debt_id IS NOT NULL AND amount < 0 AND reason IS NOT NULL AND char_length(btrim(reason)) BETWEEN 1 AND 500 AND reason !~ '[\\x01-\\x1f\\x7f-\\x9f]')");
            });

        migrationBuilder.CreateIndex(
            name: "ix_customer_opening_debts_tenant_customer",
            schema: "payments",
            table: "customer_opening_debts",
            columns: new[] { "tenant_id", "customer_id" });

        migrationBuilder.CreateIndex(
            name: "ux_customer_opening_debts_link",
            schema: "payments",
            table: "customer_opening_debts",
            columns: new[] { "tenant_id", "id", "customer_id", "entry_date", "currency", "amount" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_customer_opening_debts_one_reversal",
            schema: "payments",
            table: "customer_opening_debts",
            columns: new[] { "tenant_id", "reverses_debt_id" },
            unique: true);

        migrationBuilder.Sql(AddNegatedAmount);
        migrationBuilder.Sql(AddLink);
        migrationBuilder.Sql(RlsSql.EnableFor("payments", "customer_opening_debts"));
        migrationBuilder.Sql(RlsSql.GrantApp("payments", "customer_opening_debts", TablePrivileges.AppendOnly));
        migrationBuilder.Sql(RlsSql.PreventMutation("payments", "customer_opening_debts"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(RefuseDownWithRows);

        migrationBuilder.DropTable(
            name: "customer_opening_debts",
            schema: "payments");
    }
}
