using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Payments.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// <c>AddOrderAdvances</c> both ways: its Down drops the two tables only while neither holds a row. It runs as the role that owns the
/// tables and bypasses row-level security, as in production.
/// </summary>
public sealed class OrderAdvanceMigrationTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Before = "20261225065057_AddIdempotencyKeyUser";

    private const string OrderAdvances = "20261225120348_AddOrderAdvances";

    private const string Tables =
        "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'payments' AND table_name IN ('order_advances', 'advance_applications')";

    private const string RolePassword = "probe";

    private readonly string _database = $"erpcore_advance_{Guid.NewGuid():N}";

    private readonly string _role = $"erpcore_advance_owner_{Guid.NewGuid():N}"[..32];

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
    public async Task The_two_tables_come_with_the_upgrade_and_go_with_its_down_while_they_are_empty()
    {
        await MigrateAsync(Before);
        Assert.Equal(0, await CountAsync(Tables));

        await MigrateAsync(OrderAdvances);
        Assert.Equal(2, await CountAsync(Tables));

        await MigrateAsync(Before);
        Assert.Equal(0, await CountAsync(Tables));
    }

    [Theory]
    [InlineData(
        "order_advances",
        "customer_id, order_warehouse_id, kind, method, employee_id, employee_name",
        "gen_random_uuid(), gen_random_uuid(), 'received', 'cash', gen_random_uuid(), 'Aysel'")]
    [InlineData("advance_applications", "invoice_id", "gen_random_uuid()")]
    public async Task Down_stops_while_either_table_holds_a_row(string table, string columns, string values)
    {
        await MigrateAsync(OrderAdvances);
        await ExecuteAsync(
            $"""
             INSERT INTO payments.{table} (id, tenant_id, order_id, date, amount, currency, created_at, created_by, {columns})
             VALUES (gen_random_uuid(), gen_random_uuid(), gen_random_uuid(), '2026-12-01', 40.10, 'AZN', now(), gen_random_uuid(), {values})
             """);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(Before));

        Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
        Assert.Contains("AddOrderAdvances cannot be reverted", refused.MessageText, StringComparison.Ordinal);
        Assert.Equal(2, await CountAsync(Tables));
        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM payments.{table}"));
    }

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
