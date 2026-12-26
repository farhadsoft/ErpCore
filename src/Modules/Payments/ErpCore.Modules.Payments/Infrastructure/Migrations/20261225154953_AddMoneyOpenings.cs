using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Payments.Infrastructure.Migrations;

/// <summary>
/// The day a company starts to keep its money here, and what its tills and its bank held then (plan money out, PR 4a).
///
/// An opening figure is taken back once, by a row of the same company, method, currency and date for exactly the opposite amount. The till
/// is copied by the service and is not part of that link: it may be null, and one null would switch the whole link off.
/// </summary>
internal partial class AddMoneyOpenings : Migration
{
    // The rows are accounting records and the ledger has entries that name them. The start date alone is a setting and may go.
    private const string RefuseDownWithRows = """
        DO $guard$
        BEGIN
          IF EXISTS (SELECT 1 FROM payments.money_openings) THEN
            RAISE EXCEPTION 'AddMoneyOpenings cannot be reverted: opening money is recorded'
              USING ERRCODE = 'restrict_violation';
          END IF;
        END;
        $guard$;
        """;

    // SQL, not the EF model, for the reason AddRefundReversal gives: mapped, the column would appear as 0 in every audit row.
    private const string AddNegatedAmount =
        "ALTER TABLE payments.money_openings ADD COLUMN negated_amount numeric(18,2) GENERATED ALWAYS AS (-amount) STORED;";

    private const string AddLink = """
        ALTER TABLE payments.money_openings ADD CONSTRAINT fk_money_openings_reverses
          FOREIGN KEY (tenant_id, reverses_id, method, date, currency, negated_amount)
          REFERENCES payments.money_openings (tenant_id, id, method, date, currency, amount)
          ON DELETE NO ACTION ON UPDATE NO ACTION;
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "money_openings",
            schema: "payments",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                method = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                warehouse_id = table.Column<Guid>(type: "uuid", nullable: true),
                warehouse_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                date = table.Column<DateOnly>(type: "date", nullable: false),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                currency = table.Column<string>(type: "character(3)", nullable: false),
                reverses_id = table.Column<Guid>(type: "uuid", nullable: true),
                reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_money_openings", x => x.id);
                table.CheckConstraint("ck_money_openings_method", "method IN ('cash', 'bank')");
                table.CheckConstraint("ck_money_openings_reversal", "(reverses_id IS NULL AND amount >= 0 AND reason IS NULL) OR (reverses_id IS NOT NULL AND amount <= 0 AND reason IS NOT NULL AND char_length(btrim(reason)) BETWEEN 1 AND 500 AND reason !~ '[\\x01-\\x1f\\x7f-\\x9f]')");
                table.CheckConstraint("ck_money_openings_shop", "(warehouse_id IS NULL) = (warehouse_name IS NULL) AND (method = 'cash' OR warehouse_id IS NULL)");
            });

        migrationBuilder.CreateTable(
            name: "money_starts",
            schema: "payments",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                start_date = table.Column<DateOnly>(type: "date", nullable: false),
                set_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                set_by = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_money_starts", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ux_money_openings_link",
            schema: "payments",
            table: "money_openings",
            columns: new[] { "tenant_id", "id", "method", "date", "currency", "amount" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_money_openings_one_reversal",
            schema: "payments",
            table: "money_openings",
            columns: new[] { "tenant_id", "reverses_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_money_starts_tenant",
            schema: "payments",
            table: "money_starts",
            column: "tenant_id",
            unique: true);

        migrationBuilder.Sql(AddNegatedAmount);
        migrationBuilder.Sql(AddLink);
        migrationBuilder.Sql(RlsSql.EnableFor("payments", "money_openings"));
        migrationBuilder.Sql(RlsSql.GrantApp("payments", "money_openings", TablePrivileges.AppendOnly));
        migrationBuilder.Sql(RlsSql.PreventMutation("payments", "money_openings"));
        migrationBuilder.Sql(RlsSql.EnableFor("payments", "money_starts"));
        migrationBuilder.Sql(RlsSql.GrantApp("payments", "money_starts", TablePrivileges.NoDelete));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(RefuseDownWithRows);

        migrationBuilder.DropTable(
            name: "money_openings",
            schema: "payments");

        migrationBuilder.DropTable(
            name: "money_starts",
            schema: "payments");
    }
}
