using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Payments.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// <c>AddMoneyOut</c> on a database that has payments (GH #81): the rows keep their values and name no employee, and its Down stops
/// while money paid out is recorded. <c>AddExpenseArticles</c> on one that has expenses: their companies get the five articles, and its
/// Down stops while an expense is on an article a company added. They run as the role that owns the tables and bypasses row-level security, as in production.
/// </summary>
public sealed class MoneyOutMigrationTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Before = "20261223233000_AddRefundReversal";

    private const string MoneyOut = "20261224190000_AddMoneyOut";

    private const string Table =
        "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'payments' AND table_name = 'money_out'";

    private const string EmployeeColumns =
        "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'payments' AND table_name IN ('payments', 'refunds') AND column_name IN ('employee_id', 'employee_name')";

    private const string RolePassword = "probe";

    private readonly string _database = $"erpcore_moneyout_{Guid.NewGuid():N}";

    private readonly string _role = $"erpcore_moneyout_owner_{Guid.NewGuid():N}"[..32];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, $"CREATE ROLE {_role} WITH LOGIN PASSWORD '{RolePassword}' NOSUPERUSER BYPASSRLS NOCREATEDB NOCREATEROLE", Ct);
        await TestDatabase.ExecuteAsync(owner, $"GRANT erpcore_idempotency_sweeper TO {_role} WITH SET TRUE, INHERIT FALSE", Ct);
        await TestDatabase.ExecuteAsync(owner, $"CREATE DATABASE {_database} OWNER {_role}", Ct);
    }

    public async ValueTask DisposeAsync()
    {
        NpgsqlConnection.ClearPool(new NpgsqlConnection(ConnectionString()));
        NpgsqlConnection.ClearPool(new NpgsqlConnection(ConnectionString(asRole: true)));
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, CancellationToken.None);
        await TestDatabase.ExecuteAsync(owner, $"DROP DATABASE IF EXISTS {_database} WITH (FORCE)", CancellationToken.None);
        await TestDatabase.ExecuteAsync(owner, $"DROP ROLE IF EXISTS {_role}", CancellationToken.None);
    }

    [Fact]
    public async Task A_payment_recorded_before_names_no_employee_and_goes_through_both_ways()
    {
        await MigrateAsync(Before);
        await ExecuteAsync(
            """
            INSERT INTO payments.payments (id, tenant_id, invoice_id, payment_date, method, amount, currency, created_at, created_by)
            VALUES (gen_random_uuid(), gen_random_uuid(), gen_random_uuid(), '2026-12-01', 'bank', 40.10, 'PLN', now(), gen_random_uuid())
            """);

        await MigrateAsync(target: null);
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM payments.payments WHERE amount = 40.10 AND employee_id IS NULL AND employee_name IS NULL"));
        Assert.Equal(1, await CountAsync(Table));

        await MigrateAsync(Before);
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM payments.payments WHERE amount = 40.10"));
        Assert.Equal(0, await CountAsync(Table));
        Assert.Equal(0, await CountAsync(EmployeeColumns));
    }

    [Fact]
    public async Task Down_stops_while_the_table_holds_an_expense()
    {
        await MigrateAsync(MoneyOut);
        await ExpenseAsync(Guid.CreateVersion7(), "rent");

        var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(Before));

        Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
        Assert.Contains("AddMoneyOut cannot be reverted", refused.MessageText, StringComparison.Ordinal);
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM payments.money_out"));
        Assert.Equal(4, await CountAsync(EmployeeColumns));
    }

    [Fact]
    public async Task Companies_with_expenses_get_the_five_articles_and_the_expenses_stay_as_they_are()
    {
        const string Rows = "SELECT count(*) FROM payments.money_out WHERE category IN ('rent', 'transport')";
        await MigrateAsync(MoneyOut);
        Guid[] companies = [Guid.CreateVersion7(), Guid.CreateVersion7()];
        foreach (var company in companies)
        {
            await ExpenseAsync(company, "rent");
            await ExpenseAsync(company, "transport", 2);
        }

        await MigrateAsync(target: null);

        Assert.Equal(4, await CountAsync($"{Rows} AND category_name IS NULL"));
        Assert.Equal(10, await CountAsync("SELECT count(*) FROM payments.expense_articles"));
        foreach (var company in companies)
        {
            Assert.Equal(5, await CountAsync(
                $"SELECT count(DISTINCT code) FROM payments.expense_articles WHERE tenant_id = '{company}' AND active AND NOT for_shops AND name IS NULL"));
        }

        await MigrateAsync(MoneyOut);
        Assert.Equal(4, await CountAsync(Rows));
        await MigrateAsync(target: null);
        Assert.Equal(10, await CountAsync("SELECT count(*) FROM payments.expense_articles"));
    }

    [Fact]
    public async Task Down_stops_while_an_expense_is_on_an_article_the_company_added()
    {
        const string Code = "0123456789abcdef";
        var company = Guid.CreateVersion7();
        await MigrateAsync(target: null);
        await ExecuteAsync(
            $"""
             INSERT INTO payments.expense_articles (id, tenant_id, code, name, active, for_shops, created_at)
             VALUES (gen_random_uuid(), '{company}', '{Code}', 'Tea', true, false, now())
             """);
        await ExpenseAsync(company, Code, name: "'Tea'");

        var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(MoneyOut));

        Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
        Assert.Contains("AddExpenseArticles cannot be reverted", refused.MessageText, StringComparison.Ordinal);
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM payments.money_out WHERE category_name = 'Tea'"));
    }

    /// <summary>An expense as the owner of the tables writes it; the name column is there only after <c>AddExpenseArticles</c>.</summary>
    private Task ExpenseAsync(Guid company, string category, int number = 1, string? name = null) => ExecuteAsync(
        $"""
         INSERT INTO payments.money_out (id, tenant_id, kind, category, {(name is null ? "" : "category_name, ")}number, date, method, amount, currency, employee_id, employee_name, created_at, created_by)
         VALUES (gen_random_uuid(), '{company}', 'expense', '{category}', {(name is null ? "" : name + ", ")}'XR/2026/000{number}', '2026-12-01', 'cash', 40.10, 'PLN', gen_random_uuid(), 'Aysel', now(), gen_random_uuid())
         """);

    private async Task ExecuteAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(ConnectionString(), Ct);
        await TestDatabase.ExecuteAsync(owner, sql, Ct);
    }

    private async Task<long> CountAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(ConnectionString(), Ct);
        return await TestDatabase.CountAsync(owner, sql, Ct);
    }

    private async Task MigrateAsync(string? target)
    {
        var options = new DbContextOptionsBuilder<PaymentsDbContext>();
        options.UseErpPostgres(ConnectionString(asRole: true), typeof(PaymentsDbContext));
        await using var context = new PaymentsDbContext(options.Options);
        await context.Database.GetService<IMigrator>().MigrateAsync(target, Ct);
    }

    private string ConnectionString(bool asRole = false)
    {
        var builder = new NpgsqlConnectionStringBuilder(postgres.MigrationsConnectionString) { Database = _database };
        if (asRole)
        {
            builder.Username = _role;
            builder.Password = RolePassword;
        }

        return builder.ConnectionString;
    }
}
