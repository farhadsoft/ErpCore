using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Payments.Infrastructure.Migrations;

/// <summary>
/// An old advance of a customer is given back as money (ERPCO-1076, decision 227).
///
/// A row of the order money names an order or an old advance, never both and never neither, and an old advance is only given back, never
/// taken. The database holds a give-back to the advance's own company, customer and currency, and its undo to the same advance, customer
/// and method and exactly the opposite amount. That no more is given back than is left it cannot see: the service checks it under a lock.
/// </summary>
internal partial class AddOpeningAdvanceGiveBacks : Migration
{
    // Such a row has no order to go back to, and the ledger has entries that name it.
    private const string RefuseDownWithRows = """
        DO $guard$
        BEGIN
          IF EXISTS (SELECT 1 FROM payments.order_advances WHERE opening_advance_id IS NOT NULL) THEN
            RAISE EXCEPTION 'AddOpeningAdvanceGiveBacks cannot be reverted: old advances are given back'
              USING ERRCODE = 'restrict_violation';
          END IF;
        END;
        $guard$;
        """;

    private const string AddAdvanceLink = """
        ALTER TABLE payments.order_advances ADD CONSTRAINT fk_order_advances_opening_advance
          FOREIGN KEY (tenant_id, opening_advance_id, customer_id, currency)
          REFERENCES payments.customer_opening_advances (tenant_id, id, customer_id, currency)
          ON DELETE NO ACTION ON UPDATE NO ACTION;
        """;

    // The link of an order's money is not checked when the order is empty, so a give-back of an old advance has its own.
    private const string AddReversalLink = """
        ALTER TABLE payments.order_advances ADD CONSTRAINT fk_order_advances_opening_reverses
          FOREIGN KEY (tenant_id, reverses_id, opening_advance_id, customer_id, kind, currency, method, negated_amount)
          REFERENCES payments.order_advances (tenant_id, id, opening_advance_id, customer_id, kind, currency, method, amount)
          ON DELETE NO ACTION ON UPDATE NO ACTION;
        """;

    private const string DropLinks = """
        ALTER TABLE payments.order_advances DROP CONSTRAINT fk_order_advances_opening_reverses;
        ALTER TABLE payments.order_advances DROP CONSTRAINT fk_order_advances_opening_advance;
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<Guid>(
            name: "order_warehouse_id",
            schema: "payments",
            table: "order_advances",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.AlterColumn<Guid>(
            name: "order_id",
            schema: "payments",
            table: "order_advances",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.AddColumn<Guid>(
            name: "opening_advance_id",
            schema: "payments",
            table: "order_advances",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_order_advances_tenant_opening_advance",
            schema: "payments",
            table: "order_advances",
            columns: new[] { "tenant_id", "opening_advance_id" });

        migrationBuilder.CreateIndex(
            name: "ux_order_advances_opening_link",
            schema: "payments",
            table: "order_advances",
            columns: new[] { "tenant_id", "id", "opening_advance_id", "customer_id", "kind", "currency", "method", "amount" },
            unique: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_order_advances_opening_kind",
            schema: "payments",
            table: "order_advances",
            sql: "opening_advance_id IS NULL OR kind = 'refund'");

        migrationBuilder.AddCheckConstraint(
            name: "ck_order_advances_shop",
            schema: "payments",
            table: "order_advances",
            sql: "(order_warehouse_id IS NULL) = (opening_advance_id IS NOT NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_order_advances_source",
            schema: "payments",
            table: "order_advances",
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
            name: "ix_order_advances_tenant_opening_advance",
            schema: "payments",
            table: "order_advances");

        migrationBuilder.DropIndex(
            name: "ux_order_advances_opening_link",
            schema: "payments",
            table: "order_advances");

        migrationBuilder.DropCheckConstraint(
            name: "ck_order_advances_opening_kind",
            schema: "payments",
            table: "order_advances");

        migrationBuilder.DropCheckConstraint(
            name: "ck_order_advances_shop",
            schema: "payments",
            table: "order_advances");

        migrationBuilder.DropCheckConstraint(
            name: "ck_order_advances_source",
            schema: "payments",
            table: "order_advances");

        migrationBuilder.DropColumn(
            name: "opening_advance_id",
            schema: "payments",
            table: "order_advances");

        migrationBuilder.AlterColumn<Guid>(
            name: "order_warehouse_id",
            schema: "payments",
            table: "order_advances",
            type: "uuid",
            nullable: false,
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);

        migrationBuilder.AlterColumn<Guid>(
            name: "order_id",
            schema: "payments",
            table: "order_advances",
            type: "uuid",
            nullable: false,
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);
    }
}
