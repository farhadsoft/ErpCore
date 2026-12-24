using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Payments.Infrastructure.Migrations;

/// <summary>
/// A payment taken back by a second row (GH #95). The database itself holds the pair together: one reversal per payment, of the same
/// company, invoice, currency and method, for exactly the opposite amount. The policy, the append-only grant and the trigger of
/// <c>payments.payments</c> cover the new columns as they are.
///
/// Adding the stored <c>negated_amount</c> rewrites the table under an exclusive lock. The check refuses an old row whose amount is not
/// above zero; the service never wrote one.
/// </summary>
[DbContext(typeof(PaymentsDbContext))]
[Migration("20261223190000_AddPaymentReversal")]
internal class AddPaymentReversal : Migration
{
    // Without its link a reversal is a negative payment nobody can explain, so the columns stay while one exists.
    private const string RefuseDownWithReversals = """
        DO $guard$
        BEGIN
          IF EXISTS (SELECT 1 FROM payments.payments WHERE reverses_payment_id IS NOT NULL) THEN
            RAISE EXCEPTION 'AddPaymentReversal cannot be reverted: payments.payments holds payments that were undone'
              USING ERRCODE = 'restrict_violation';
          END IF;
        END;
        $guard$;
        """;

    // SQL, not the EF model: the link needs the opposite of the original's amount as a column. Mapped in EF, that column would appear in
    // the audit row of every payment with the value 0, which it has before the insert.
    private const string AddNegatedAmount =
        "ALTER TABLE payments.payments ADD COLUMN negated_amount numeric(18,2) GENERATED ALWAYS AS (-amount) STORED;";

    private const string AddLink = """
        ALTER TABLE payments.payments ADD CONSTRAINT fk_payments_reverses
          FOREIGN KEY (tenant_id, reverses_payment_id, invoice_id, currency, method, negated_amount)
          REFERENCES payments.payments (tenant_id, id, invoice_id, currency, method, amount)
          ON DELETE NO ACTION ON UPDATE NO ACTION;
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "reverses_payment_id",
            schema: "payments",
            table: "payments",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "reason",
            schema: "payments",
            table: "payments",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.Sql(AddNegatedAmount);

        migrationBuilder.AddCheckConstraint(
            name: "ck_payments_reversal",
            schema: "payments",
            table: "payments",
            sql: PaymentsDbContext.ReversalCheck);

        migrationBuilder.CreateIndex(
            name: "ux_payments_link",
            schema: "payments",
            table: "payments",
            columns: new[] { "tenant_id", "id", "invoice_id", "currency", "method", "amount" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_payments_one_reversal",
            schema: "payments",
            table: "payments",
            columns: new[] { "tenant_id", "reverses_payment_id" },
            unique: true);

        migrationBuilder.Sql(AddLink);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(RefuseDownWithReversals);
        migrationBuilder.Sql("ALTER TABLE payments.payments DROP CONSTRAINT fk_payments_reverses;");

        migrationBuilder.DropIndex(name: "ux_payments_one_reversal", schema: "payments", table: "payments");
        migrationBuilder.DropIndex(name: "ux_payments_link", schema: "payments", table: "payments");
        migrationBuilder.DropCheckConstraint(name: "ck_payments_reversal", schema: "payments", table: "payments");

        migrationBuilder.DropColumn(name: "negated_amount", schema: "payments", table: "payments");
        migrationBuilder.DropColumn(name: "reason", schema: "payments", table: "payments");
        migrationBuilder.DropColumn(name: "reverses_payment_id", schema: "payments", table: "payments");
    }
}
