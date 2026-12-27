using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Payments.Infrastructure.Migrations;

/// <summary>
/// A payment may pay an old debt instead of an invoice (ERPCO-683): <c>invoice_id</c> becomes nullable, a row names exactly one of the
/// two, and the debt is one of the same company.
///
/// The link of an undo to its original (AddPaymentReversal) included <c>invoice_id</c>. With a nullable column in it PostgreSQL would
/// skip the whole check for every debt payment, so it is rebuilt on <c>document_id</c>, which of the two ids is set, and
/// <c>is_old_debt</c>, which says which it was. Neither is mapped in EF, for the reason <c>negated_amount</c> is not. Adding the stored
/// columns rewrites the table under an exclusive lock.
/// </summary>
internal partial class AddDebtPayments : Migration
{
    // A debt payment has no invoice to fall back on, so the columns stay while one exists.
    private const string RefuseDownWithDebtPayments = """
        DO $guard$
        BEGIN
          IF EXISTS (SELECT 1 FROM payments.payments WHERE opening_debt_id IS NOT NULL) THEN
            RAISE EXCEPTION 'AddDebtPayments cannot be reverted: payments of old debts are recorded'
              USING ERRCODE = 'restrict_violation';
          END IF;
        END;
        $guard$;
        """;

    private const string DropReversalLink = "ALTER TABLE payments.payments DROP CONSTRAINT fk_payments_reverses;";

    private const string AddDocumentColumns = """
        ALTER TABLE payments.payments
          ADD COLUMN document_id uuid GENERATED ALWAYS AS (COALESCE(invoice_id, opening_debt_id)) STORED,
          ADD COLUMN is_old_debt boolean GENERATED ALWAYS AS (opening_debt_id IS NOT NULL) STORED;
        """;

    private const string AddReversalLink = """
        CREATE UNIQUE INDEX ux_payments_link ON payments.payments (tenant_id, id, document_id, is_old_debt, currency, method, amount);
        ALTER TABLE payments.payments ADD CONSTRAINT fk_payments_reverses
          FOREIGN KEY (tenant_id, reverses_payment_id, document_id, is_old_debt, currency, method, negated_amount)
          REFERENCES payments.payments (tenant_id, id, document_id, is_old_debt, currency, method, amount)
          ON DELETE NO ACTION ON UPDATE NO ACTION;
        """;

    // With the company in the key: a foreign key is checked past row level security.
    private const string AddDebtLink = """
        ALTER TABLE payments.payments ADD CONSTRAINT fk_payments_opening_debt
          FOREIGN KEY (tenant_id, opening_debt_id)
          REFERENCES payments.customer_opening_debts (tenant_id, id)
          ON DELETE NO ACTION ON UPDATE NO ACTION;
        """;

    // The link as AddPaymentReversal wrote it.
    private const string AddInvoiceReversalLink = """
        ALTER TABLE payments.payments ADD CONSTRAINT fk_payments_reverses
          FOREIGN KEY (tenant_id, reverses_payment_id, invoice_id, currency, method, negated_amount)
          REFERENCES payments.payments (tenant_id, id, invoice_id, currency, method, amount)
          ON DELETE NO ACTION ON UPDATE NO ACTION;
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(DropReversalLink);
        migrationBuilder.DropIndex(name: "ux_payments_link", schema: "payments", table: "payments");

        migrationBuilder.AlterColumn<Guid>(
            name: "invoice_id",
            schema: "payments",
            table: "payments",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.AddColumn<Guid>(
            name: "opening_debt_id",
            schema: "payments",
            table: "payments",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_payments_target",
            schema: "payments",
            table: "payments",
            sql: "num_nonnulls(invoice_id, opening_debt_id) = 1");

        migrationBuilder.CreateIndex(
            name: "ix_payments_tenant_debt",
            schema: "payments",
            table: "payments",
            columns: new[] { "tenant_id", "opening_debt_id" });

        migrationBuilder.CreateIndex(
            name: "ux_customer_opening_debts_tenant_id",
            schema: "payments",
            table: "customer_opening_debts",
            columns: new[] { "tenant_id", "id" },
            unique: true);

        migrationBuilder.Sql(AddDocumentColumns);
        migrationBuilder.Sql(AddReversalLink);
        migrationBuilder.Sql(AddDebtLink);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(RefuseDownWithDebtPayments);
        migrationBuilder.Sql("ALTER TABLE payments.payments DROP CONSTRAINT fk_payments_opening_debt;");
        migrationBuilder.Sql(DropReversalLink);
        migrationBuilder.Sql("DROP INDEX payments.ux_payments_link;");
        migrationBuilder.Sql("ALTER TABLE payments.payments DROP COLUMN document_id, DROP COLUMN is_old_debt;");

        migrationBuilder.DropIndex(name: "ux_customer_opening_debts_tenant_id", schema: "payments", table: "customer_opening_debts");
        migrationBuilder.DropIndex(name: "ix_payments_tenant_debt", schema: "payments", table: "payments");
        migrationBuilder.DropCheckConstraint(name: "ck_payments_target", schema: "payments", table: "payments");
        migrationBuilder.DropColumn(name: "opening_debt_id", schema: "payments", table: "payments");

        migrationBuilder.AlterColumn<Guid>(
            name: "invoice_id",
            schema: "payments",
            table: "payments",
            type: "uuid",
            nullable: false,
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);

        migrationBuilder.CreateIndex(
            name: "ux_payments_link",
            schema: "payments",
            table: "payments",
            columns: new[] { "tenant_id", "id", "invoice_id", "currency", "method", "amount" },
            unique: true);

        migrationBuilder.Sql(AddInvoiceReversalLink);
    }
}
