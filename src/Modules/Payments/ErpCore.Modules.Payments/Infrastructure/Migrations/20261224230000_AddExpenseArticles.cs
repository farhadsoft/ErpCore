using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Payments.Infrastructure.Migrations;

/// <summary>
/// The company keeps its own list of what an expense is for (GH #81). The five fixed categories become the first articles of every
/// company that has recorded an expense; any other company gets them on first use. No expense row is rewritten: its category is now the
/// code of an article, and a foreign key holds it instead of the fixed list.
/// </summary>
[DbContext(typeof(PaymentsDbContext))]
[Migration("20261224230000_AddExpenseArticles")]
internal class AddExpenseArticles : Migration
{
    // Without the table such a row would lose what it was for, and the old fixed list would refuse it.
    private const string RefuseDownWithOwnArticles = """
        DO $guard$
        BEGIN
          IF EXISTS (SELECT 1 FROM payments.money_out
                     WHERE category IS NOT NULL AND category NOT IN ('rent', 'salary', 'transport', 'utilities', 'other')) THEN
            RAISE EXCEPTION 'AddExpenseArticles cannot be reverted: payments.money_out has expenses on the company''s own articles'
              USING ERRCODE = 'restrict_violation';
          END IF;
        END;
        $guard$;
        """;

    private const string AddBuiltIns = """
        INSERT INTO payments.expense_articles (id, tenant_id, code, active, for_shops, created_at)
        SELECT gen_random_uuid(), company.tenant_id, builtin.code, true, false, now()
        FROM (SELECT DISTINCT tenant_id FROM payments.money_out) AS company
        CROSS JOIN (VALUES ('rent'), ('salary'), ('transport'), ('utilities'), ('other')) AS builtin (code);
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "expense_articles",
            schema: "payments",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                active = table.Column<bool>(type: "boolean", nullable: false),
                for_shops = table.Column<bool>(type: "boolean", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_expense_articles", x => x.id);
                table.UniqueConstraint("uq_expense_articles_code", x => new { x.tenant_id, x.code });
                table.CheckConstraint("ck_expense_articles_name", PaymentsDbContext.ArticleNameCheck);
                table.CheckConstraint("ck_expense_articles_for_shops", PaymentsDbContext.ArticleForShopsCheck);
            });

        // SQL, because the EF model has no index on an expression.
        migrationBuilder.Sql(
            $"CREATE UNIQUE INDEX {PaymentsDbContext.ArticleNameIndex} ON payments.expense_articles (tenant_id, lower(name));");

        // An article is retired, never deleted: the runtime role has no DELETE.
        migrationBuilder.Sql(RlsSql.EnableFor("payments", "expense_articles"));
        migrationBuilder.Sql(RlsSql.GrantApp("payments", "expense_articles", TablePrivileges.NoDelete));
        migrationBuilder.Sql(AddBuiltIns);

        migrationBuilder.AddColumn<string>(
            name: "category_name",
            schema: "payments",
            table: "money_out",
            type: "character varying(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.DropCheckConstraint(name: "ck_money_out_expense", schema: "payments", table: "money_out");
        migrationBuilder.AddCheckConstraint(
            name: "ck_money_out_expense",
            schema: "payments",
            table: "money_out",
            sql: PaymentsDbContext.ExpenseArticleCheck);

        migrationBuilder.CreateIndex(
            name: "ix_money_out_tenant_category",
            schema: "payments",
            table: "money_out",
            columns: new[] { "tenant_id", "category" });

        migrationBuilder.AddForeignKey(
            name: "fk_money_out_article",
            schema: "payments",
            table: "money_out",
            columns: new[] { "tenant_id", "category" },
            principalSchema: "payments",
            principalTable: "expense_articles",
            principalColumns: new[] { "tenant_id", "code" },
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(RefuseDownWithOwnArticles);

        migrationBuilder.DropForeignKey(name: "fk_money_out_article", schema: "payments", table: "money_out");
        migrationBuilder.DropIndex(name: "ix_money_out_tenant_category", schema: "payments", table: "money_out");
        migrationBuilder.DropCheckConstraint(name: "ck_money_out_expense", schema: "payments", table: "money_out");
        migrationBuilder.AddCheckConstraint(
            name: "ck_money_out_expense",
            schema: "payments",
            table: "money_out",
            sql: PaymentsDbContext.ExpenseCheck);
        migrationBuilder.DropColumn(name: "category_name", schema: "payments", table: "money_out");
        migrationBuilder.DropTable(name: "expense_articles", schema: "payments");
    }
}
