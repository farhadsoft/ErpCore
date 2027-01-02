using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Payments.Infrastructure.Migrations;

/// <summary>
/// An old advance of a customer pays that customer's invoices (ERPCO-1076, decision 227).
///
/// A use names an order or an old advance, never both and never neither. The database holds a use of an old advance to the advance's own
/// company, customer and currency, and its undo to the same advance, customer, invoice and exactly the opposite amount. That the invoice is
/// the same customer's it cannot see: invoices are in another schema, and the service checks it.
/// </summary>
internal partial class AddOpeningAdvanceUses : Migration
{
    // Such a row has no order to go back to, and the ledger has entries that name it.
    private const string RefuseDownWithRows = """
        DO $guard$
        BEGIN
          IF EXISTS (SELECT 1 FROM payments.advance_applications WHERE opening_advance_id IS NOT NULL) THEN
            RAISE EXCEPTION 'AddOpeningAdvanceUses cannot be reverted: old advances are used on invoices'
              USING ERRCODE = 'restrict_violation';
          END IF;
        END;
        $guard$;
        """;

    private const string AddAdvanceLink = """
        ALTER TABLE payments.advance_applications ADD CONSTRAINT fk_advance_applications_opening_advance
          FOREIGN KEY (tenant_id, opening_advance_id, customer_id, currency)
          REFERENCES payments.customer_opening_advances (tenant_id, id, customer_id, currency)
          ON DELETE NO ACTION ON UPDATE NO ACTION;
        """;

    // The link of an order's use is not checked when the order is empty, so a use of an old advance has its own.
    private const string AddReversalLink = """
        ALTER TABLE payments.advance_applications ADD CONSTRAINT fk_advance_applications_opening_reverses
          FOREIGN KEY (tenant_id, reverses_id, opening_advance_id, customer_id, invoice_id, currency, negated_amount)
          REFERENCES payments.advance_applications (tenant_id, id, opening_advance_id, customer_id, invoice_id, currency, amount)
          ON DELETE NO ACTION ON UPDATE NO ACTION;
        """;

    private const string DropLinks = """
        ALTER TABLE payments.advance_applications DROP CONSTRAINT fk_advance_applications_opening_reverses;
        ALTER TABLE payments.advance_applications DROP CONSTRAINT fk_advance_applications_opening_advance;
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ux_advance_applications_invoice",
            schema: "payments",
            table: "advance_applications");

        migrationBuilder.AlterColumn<Guid>(
            name: "order_id",
            schema: "payments",
            table: "advance_applications",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.AddColumn<Guid>(
            name: "customer_id",
            schema: "payments",
            table: "advance_applications",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "opening_advance_id",
            schema: "payments",
            table: "advance_applications",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ux_customer_opening_advances_use",
            schema: "payments",
            table: "customer_opening_advances",
            columns: new[] { "tenant_id", "id", "customer_id", "currency" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_advance_applications_tenant_opening_advance",
            schema: "payments",
            table: "advance_applications",
            columns: new[] { "tenant_id", "opening_advance_id" });

        migrationBuilder.CreateIndex(
            name: "ux_advance_applications_invoice",
            schema: "payments",
            table: "advance_applications",
            columns: new[] { "tenant_id", "invoice_id" },
            unique: true,
            filter: "reverses_id IS NULL AND order_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ux_advance_applications_opening_link",
            schema: "payments",
            table: "advance_applications",
            columns: new[] { "tenant_id", "id", "opening_advance_id", "customer_id", "invoice_id", "currency", "amount" },
            unique: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_advance_applications_customer",
            schema: "payments",
            table: "advance_applications",
            sql: "(customer_id IS NULL) = (opening_advance_id IS NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_advance_applications_source",
            schema: "payments",
            table: "advance_applications",
            sql: "num_nonnulls(order_id, opening_advance_id) = 1");

        migrationBuilder.Sql(AddAdvanceLink);
        migrationBuilder.Sql(AddReversalLink);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(RefuseDownWithRows);
        migrationBuilder.Sql(DropLinks);

        migrationBuilder.DropIndex(
            name: "ux_customer_opening_advances_use",
            schema: "payments",
            table: "customer_opening_advances");

        migrationBuilder.DropIndex(
            name: "ix_advance_applications_tenant_opening_advance",
            schema: "payments",
            table: "advance_applications");

        migrationBuilder.DropIndex(
            name: "ux_advance_applications_invoice",
            schema: "payments",
            table: "advance_applications");

        migrationBuilder.DropIndex(
            name: "ux_advance_applications_opening_link",
            schema: "payments",
            table: "advance_applications");

        migrationBuilder.DropCheckConstraint(
            name: "ck_advance_applications_customer",
            schema: "payments",
            table: "advance_applications");

        migrationBuilder.DropCheckConstraint(
            name: "ck_advance_applications_source",
            schema: "payments",
            table: "advance_applications");

        migrationBuilder.DropColumn(
            name: "customer_id",
            schema: "payments",
            table: "advance_applications");

        migrationBuilder.DropColumn(
            name: "opening_advance_id",
            schema: "payments",
            table: "advance_applications");

        migrationBuilder.AlterColumn<Guid>(
            name: "order_id",
            schema: "payments",
            table: "advance_applications",
            type: "uuid",
            nullable: false,
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);

        migrationBuilder.CreateIndex(
            name: "ux_advance_applications_invoice",
            schema: "payments",
            table: "advance_applications",
            columns: new[] { "tenant_id", "invoice_id" },
            unique: true,
            filter: "reverses_id IS NULL");
    }
}
