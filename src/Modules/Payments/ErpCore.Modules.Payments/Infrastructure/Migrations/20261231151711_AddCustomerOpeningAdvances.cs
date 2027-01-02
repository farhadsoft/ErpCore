using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Payments.Infrastructure.Migrations;

/// <summary>
/// What customers had paid in advance on the day a company starts (ERPCO-1076, decision 227).
///
/// An advance is taken back once, by a row of the same company, customer, entry date and currency for exactly the opposite amount, so the
/// database itself keeps the undo on the advance's own date and customer.
/// </summary>
internal partial class AddCustomerOpeningAdvances : Migration
{
    // The rows are accounting records and the ledger has entries that name them.
    private const string RefuseDownWithRows = """
        DO $guard$
        BEGIN
          IF EXISTS (SELECT 1 FROM payments.customer_opening_advances) THEN
            RAISE EXCEPTION 'AddCustomerOpeningAdvances cannot be reverted: old advances are recorded'
              USING ERRCODE = 'restrict_violation';
          END IF;
        END;
        $guard$;
        """;

    // SQL, not the EF model, for the reason AddRefundReversal gives: mapped, the column would appear as 0 in every audit row.
    private const string AddNegatedAmount =
        "ALTER TABLE payments.customer_opening_advances ADD COLUMN negated_amount numeric(18,2) GENERATED ALWAYS AS (-amount) STORED;";

    private const string AddLink = """
        ALTER TABLE payments.customer_opening_advances ADD CONSTRAINT fk_customer_opening_advances_reverses
          FOREIGN KEY (tenant_id, reverses_id, customer_id, entry_date, currency, negated_amount)
          REFERENCES payments.customer_opening_advances (tenant_id, id, customer_id, entry_date, currency, amount)
          ON DELETE NO ACTION ON UPDATE NO ACTION;
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "customer_opening_advances",
            schema: "payments",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                old_number = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                document_date = table.Column<DateOnly>(type: "date", nullable: false),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                currency = table.Column<string>(type: "character(3)", nullable: false),
                entry_date = table.Column<DateOnly>(type: "date", nullable: false),
                reverses_id = table.Column<Guid>(type: "uuid", nullable: true),
                reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_customer_opening_advances", x => x.id);
                table.CheckConstraint("ck_customer_opening_advances_dates", "document_date < entry_date");
                table.CheckConstraint("ck_customer_opening_advances_number", "char_length(old_number) BETWEEN 1 AND 64 AND old_number = btrim(old_number) AND old_number !~ '[\\x01-\\x1f\\x7f-\\x9f]'");
                table.CheckConstraint("ck_customer_opening_advances_reversal", "(reverses_id IS NULL AND amount > 0 AND reason IS NULL) OR (reverses_id IS NOT NULL AND amount < 0 AND reason IS NOT NULL AND char_length(btrim(reason)) BETWEEN 1 AND 500 AND reason !~ '[\\x01-\\x1f\\x7f-\\x9f]')");
            });

        migrationBuilder.CreateIndex(
            name: "ix_customer_opening_advances_tenant_customer",
            schema: "payments",
            table: "customer_opening_advances",
            columns: new[] { "tenant_id", "customer_id" });

        migrationBuilder.CreateIndex(
            name: "ux_customer_opening_advances_link",
            schema: "payments",
            table: "customer_opening_advances",
            columns: new[] { "tenant_id", "id", "customer_id", "entry_date", "currency", "amount" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_customer_opening_advances_one_reversal",
            schema: "payments",
            table: "customer_opening_advances",
            columns: new[] { "tenant_id", "reverses_id" },
            unique: true);

        migrationBuilder.Sql(AddNegatedAmount);
        migrationBuilder.Sql(AddLink);
        migrationBuilder.Sql(RlsSql.EnableFor("payments", "customer_opening_advances"));
        migrationBuilder.Sql(RlsSql.GrantApp("payments", "customer_opening_advances", TablePrivileges.AppendOnly));
        migrationBuilder.Sql(RlsSql.PreventMutation("payments", "customer_opening_advances"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(RefuseDownWithRows);

        migrationBuilder.DropTable(
            name: "customer_opening_advances",
            schema: "payments");
    }
}
