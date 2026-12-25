using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Payments.Infrastructure.Migrations;

/// <summary>
/// Money the company pays out (GH #81), and the employee on payments and refunds. One table for every kind of money out: expenses now,
/// supplier payments, opening balances and transfers later, so the shops, the supplier and the employee are there from the start.
///
/// A row is taken back once, by a row of the same company, kind, number, currency and method for exactly the opposite amount. The shops,
/// the category, the supplier and the employee are copied by the service and are not part of that link: some may be null, and one null
/// would switch the whole link off. Payments and refunds recorded before this keep a null employee: nobody knows who it was.
/// </summary>
[DbContext(typeof(PaymentsDbContext))]
[Migration("20261224190000_AddMoneyOut")]
internal class AddMoneyOut : Migration
{
    // The rows are accounting records and the ledger has entries that name them, so the table stays while it holds one.
    private const string RefuseDownWithRows = """
        DO $guard$
        BEGIN
          IF EXISTS (SELECT 1 FROM payments.money_out) THEN
            RAISE EXCEPTION 'AddMoneyOut cannot be reverted: payments.money_out holds money that was paid out'
              USING ERRCODE = 'restrict_violation';
          END IF;
        END;
        $guard$;
        """;

    // SQL, not the EF model, for the reason AddRefundReversal gives: mapped, the column would appear as 0 in every audit row.
    private const string AddNegatedAmount =
        "ALTER TABLE payments.money_out ADD COLUMN negated_amount numeric(18,2) GENERATED ALWAYS AS (-amount) STORED;";

    private const string AddLink = """
        ALTER TABLE payments.money_out ADD CONSTRAINT fk_money_out_reverses
          FOREIGN KEY (tenant_id, reverses_id, kind, number, currency, method, negated_amount)
          REFERENCES payments.money_out (tenant_id, id, kind, number, currency, method, amount)
          ON DELETE NO ACTION ON UPDATE NO ACTION;
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        foreach (var table in new[] { "payments", "refunds" })
        {
            migrationBuilder.AddColumn<Guid>(
                name: "employee_id",
                schema: "payments",
                table: table,
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "employee_name",
                schema: "payments",
                table: table,
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: $"ck_{table}_employee",
                schema: "payments",
                table: table,
                sql: PaymentsDbContext.EmployeeCheck);
        }

        migrationBuilder.CreateTable(
            name: "money_out",
            schema: "payments",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                category = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                number = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                date = table.Column<DateOnly>(type: "date", nullable: false),
                method = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                currency = table.Column<string>(type: "character(3)", nullable: false),
                warehouse_id = table.Column<Guid>(type: "uuid", nullable: true),
                warehouse_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                target_warehouse_id = table.Column<Guid>(type: "uuid", nullable: true),
                target_warehouse_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                supplier_id = table.Column<Guid>(type: "uuid", nullable: true),
                supplier_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                employee_id = table.Column<Guid>(type: "uuid", nullable: false),
                employee_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                comment = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                reverses_id = table.Column<Guid>(type: "uuid", nullable: true),
                reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_money_out", x => x.id);
                table.CheckConstraint("ck_money_out_kind", "kind IN ('expense')");
                table.CheckConstraint("ck_money_out_method", "method IN ('cash', 'bank')");
                table.CheckConstraint("ck_money_out_reversal", PaymentsDbContext.MoneyOutReversalCheck);
                table.CheckConstraint("ck_money_out_expense", PaymentsDbContext.ExpenseCheck);
                table.CheckConstraint("ck_money_out_names", PaymentsDbContext.MoneyOutNamesCheck);
                table.CheckConstraint("ck_money_out_comment", PaymentsDbContext.CommentCheck);
            });

        migrationBuilder.Sql(AddNegatedAmount);

        migrationBuilder.CreateIndex(
            name: "ix_money_out_tenant_kind_date",
            schema: "payments",
            table: "money_out",
            columns: new[] { "tenant_id", "kind", "date" });

        migrationBuilder.CreateIndex(
            name: "ux_money_out_number",
            schema: "payments",
            table: "money_out",
            columns: new[] { "tenant_id", "number" },
            unique: true,
            filter: "reverses_id IS NULL");

        migrationBuilder.CreateIndex(
            name: "ux_money_out_link",
            schema: "payments",
            table: "money_out",
            columns: new[] { "tenant_id", "id", "kind", "number", "currency", "method", "amount" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_money_out_one_reversal",
            schema: "payments",
            table: "money_out",
            columns: new[] { "tenant_id", "reverses_id" },
            unique: true);

        migrationBuilder.Sql(AddLink);

        // A financial record like a payment: the runtime role may read and append only, and a trigger refuses every mutation for every
        // role, the owner included.
        migrationBuilder.Sql(RlsSql.EnableFor("payments", "money_out"));
        migrationBuilder.Sql(RlsSql.GrantApp("payments", "money_out", TablePrivileges.AppendOnly));
        migrationBuilder.Sql(RlsSql.PreventMutation("payments", "money_out"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(RefuseDownWithRows);

        migrationBuilder.DropTable(name: "money_out", schema: "payments");

        foreach (var table in new[] { "payments", "refunds" })
        {
            migrationBuilder.DropCheckConstraint(name: $"ck_{table}_employee", schema: "payments", table: table);
            migrationBuilder.DropColumn(name: "employee_name", schema: "payments", table: table);
            migrationBuilder.DropColumn(name: "employee_id", schema: "payments", table: table);
        }
    }
}
