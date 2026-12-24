using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Payments.Infrastructure.Migrations;

/// <summary>
/// A refund taken back by a second row (GH #95), held together by the database as <c>AddPaymentReversal</c> holds a payment and its undo:
/// one reversal per refund, of the same company, invoice, currency and method, for exactly the opposite amount. The till is copied by the
/// service and is not part of the link: it may be null, and one null would switch the whole link off. The policy, the append-only grant
/// and the trigger of <c>payments.refunds</c> cover the new columns as they are.
/// </summary>
[DbContext(typeof(PaymentsDbContext))]
[Migration("20261223233000_AddRefundReversal")]
internal class AddRefundReversal : Migration
{
    // Without its link a reversal is a negative refund nobody can explain, so the columns stay while one exists.
    private const string RefuseDownWithReversals = """
        DO $guard$
        BEGIN
          IF EXISTS (SELECT 1 FROM payments.refunds WHERE reverses_refund_id IS NOT NULL) THEN
            RAISE EXCEPTION 'AddRefundReversal cannot be reverted: payments.refunds holds refunds that were undone'
              USING ERRCODE = 'restrict_violation';
          END IF;
        END;
        $guard$;
        """;

    // SQL, not the EF model: the link needs the opposite of the original's amount as a column. Mapped in EF, that column would appear in
    // the audit row of every refund with the value 0, which it has before the insert.
    private const string AddNegatedAmount =
        "ALTER TABLE payments.refunds ADD COLUMN negated_amount numeric(18,2) GENERATED ALWAYS AS (-amount) STORED;";

    private const string AddLink = """
        ALTER TABLE payments.refunds ADD CONSTRAINT fk_refunds_reverses
          FOREIGN KEY (tenant_id, reverses_refund_id, invoice_id, currency, method, negated_amount)
          REFERENCES payments.refunds (tenant_id, id, invoice_id, currency, method, amount)
          ON DELETE NO ACTION ON UPDATE NO ACTION;
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "reverses_refund_id",
            schema: "payments",
            table: "refunds",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "reason",
            schema: "payments",
            table: "refunds",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.Sql(AddNegatedAmount);

        migrationBuilder.DropCheckConstraint(name: "ck_refunds_amount", schema: "payments", table: "refunds");
        migrationBuilder.AddCheckConstraint(
            name: "ck_refunds_reversal",
            schema: "payments",
            table: "refunds",
            sql: PaymentsDbContext.RefundReversalCheck);

        migrationBuilder.CreateIndex(
            name: "ux_refunds_link",
            schema: "payments",
            table: "refunds",
            columns: new[] { "tenant_id", "id", "invoice_id", "currency", "method", "amount" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_refunds_one_reversal",
            schema: "payments",
            table: "refunds",
            columns: new[] { "tenant_id", "reverses_refund_id" },
            unique: true);

        migrationBuilder.Sql(AddLink);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(RefuseDownWithReversals);
        migrationBuilder.Sql("ALTER TABLE payments.refunds DROP CONSTRAINT fk_refunds_reverses;");

        migrationBuilder.DropIndex(name: "ux_refunds_one_reversal", schema: "payments", table: "refunds");
        migrationBuilder.DropIndex(name: "ux_refunds_link", schema: "payments", table: "refunds");
        migrationBuilder.DropCheckConstraint(name: "ck_refunds_reversal", schema: "payments", table: "refunds");
        migrationBuilder.AddCheckConstraint(name: "ck_refunds_amount", schema: "payments", table: "refunds", sql: "amount > 0");

        migrationBuilder.DropColumn(name: "negated_amount", schema: "payments", table: "refunds");
        migrationBuilder.DropColumn(name: "reason", schema: "payments", table: "refunds");
        migrationBuilder.DropColumn(name: "reverses_refund_id", schema: "payments", table: "refunds");
    }
}
