using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Payments.Infrastructure.Migrations;

/// <summary>
/// Lets <c>payments.money_out</c> hold a transfer between the tills and the bank and the owner's money (plan money out, PR 4b). A transfer
/// says with <c>target_method</c> what its other side is; every row written before is an expense and has none.
///
/// The link of an undo to its original does not cover the new column: it is null for all but a transfer, and one null would switch the
/// whole link off. The service copies it, as it copies the shops.
/// </summary>
internal partial class AddMoneyMoves : Migration
{
    // The rows are accounting records and the ledger has entries that name them; the older table has no place for them.
    private const string RefuseDownWithRows = """
        DO $guard$
        BEGIN
          IF EXISTS (SELECT 1 FROM payments.money_out WHERE kind <> 'expense') THEN
            RAISE EXCEPTION 'AddMoneyMoves cannot be reverted: a transfer or the owner''s money is recorded'
              USING ERRCODE = 'restrict_violation';
          END IF;
        END;
        $guard$;
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_money_out_kind",
            schema: "payments",
            table: "money_out");

        migrationBuilder.AddColumn<string>(
            name: "target_method",
            schema: "payments",
            table: "money_out",
            type: "character varying(8)",
            maxLength: 8,
            nullable: true);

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

        migrationBuilder.AddCheckConstraint(
            name: "ck_money_out_transfer",
            schema: "payments",
            table: "money_out",
            sql: "(kind = 'transfer') = (target_method IS NOT NULL) AND (target_method IS NOT NULL OR target_warehouse_id IS NULL) AND (target_method IS NULL OR (target_method IN ('cash', 'bank') AND (target_method = 'cash' OR target_warehouse_id IS NULL) AND NOT (method = target_method AND warehouse_id IS NOT DISTINCT FROM target_warehouse_id)))");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(RefuseDownWithRows);

        migrationBuilder.DropCheckConstraint(
            name: "ck_money_out_kind",
            schema: "payments",
            table: "money_out");

        migrationBuilder.DropCheckConstraint(
            name: "ck_money_out_move",
            schema: "payments",
            table: "money_out");

        migrationBuilder.DropCheckConstraint(
            name: "ck_money_out_transfer",
            schema: "payments",
            table: "money_out");

        migrationBuilder.DropColumn(
            name: "target_method",
            schema: "payments",
            table: "money_out");

        migrationBuilder.AddCheckConstraint(
            name: "ck_money_out_kind",
            schema: "payments",
            table: "money_out",
            sql: "kind IN ('expense')");
    }
}
