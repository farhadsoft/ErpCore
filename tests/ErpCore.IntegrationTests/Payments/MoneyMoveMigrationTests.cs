using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Payments.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// <c>AddMoneyMoves</c> both ways: an expense recorded before it stays as it was, and its Down runs only while the table holds nothing but
/// expenses. It runs as the role that owns the tables and bypasses row-level security, as in production.
/// </summary>
public sealed class MoneyMoveMigrationTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Before = "20261225154953_AddMoneyOpenings";

    private const string MoneyMoves = "20261226054214_AddMoneyMoves";

    private const string Column =
        "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'payments' AND table_name = 'money_out' AND column_name = 'target_method'";

    private const string Expenses = "SELECT count(*) FROM payments.money_out WHERE kind = 'expense' AND number = 'XR/2026/0001'";

    private const string RolePassword = "probe";

    private readonly string _database = $"erpcore_move_{Guid.NewGuid():N}";

    private readonly string _role = $"erpcore_move_owner_{Guid.NewGuid():N}"[..32];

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
    public async Task An_expense_lives_through_the_upgrade_and_its_down()
    {
        await MigrateAsync(Before);
        await ExecuteAsync(
            """
            WITH article AS (
              INSERT INTO payments.expense_articles (id, tenant_id, code, active, for_shops, created_at)
              VALUES (gen_random_uuid(), '0199f000-0000-7000-8000-000000000001', 'other', true, false, now()) RETURNING tenant_id)
            SELECT 1 FROM article
            """);
        await ExecuteAsync(Row("expense", "XR/2026/0001", category: "'other'"));

        await MigrateAsync(MoneyMoves);
        Assert.Equal((1, 1), (await CountAsync(Column), await CountAsync(Expenses)));

        await MigrateAsync(Before);
        Assert.Equal((0, 1), (await CountAsync(Column), await CountAsync(Expenses)));
        var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(Row("owner_in", "SP/2026/0001")));
        Assert.Equal("ck_money_out_kind", refused.ConstraintName);
    }

    [Fact]
    public async Task Down_stops_while_money_was_moved()
    {
        await MigrateAsync(MoneyMoves);
        await ExecuteAsync(Row("owner_in", "SP/2026/0001"));

        var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(Before));

        Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
        Assert.Contains("AddMoneyMoves cannot be reverted", refused.MessageText, StringComparison.Ordinal);
        Assert.Equal((1, 1), (await CountAsync(Column), await CountAsync("SELECT count(*) FROM payments.money_out")));
    }

    private static string Row(string kind, string number, string category = "NULL") =>
        $"""
         INSERT INTO payments.money_out
           (id, tenant_id, kind, category, number, date, method, amount, currency, employee_id, employee_name, created_at, created_by)
         VALUES (gen_random_uuid(), '0199f000-0000-7000-8000-000000000001', '{kind}', {category}, '{number}', '2026-12-23', 'cash', 10.00, 'AZN',
           gen_random_uuid(), 'Aysel', now(), gen_random_uuid())
         """;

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

    private async Task MigrateAsync(string target)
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
