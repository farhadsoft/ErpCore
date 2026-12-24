using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Payments.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// <c>AddRefundReversal</c> on a database that has refunds (GH #95): the rows keep their values, and its Down stops while an undone
/// refund exists. It runs as the role that owns the tables and bypasses row-level security, as in production.
/// </summary>
public sealed class RefundUndoMigrationTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Before = "20261223190000_AddPaymentReversal";

    private const string NewColumns =
        "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'payments' AND table_name = 'refunds' AND column_name IN ('reverses_refund_id', 'reason', 'negated_amount')";

    private const string RolePassword = "probe";

    private readonly string _database = $"erpcore_unrefund_{Guid.NewGuid():N}";

    private readonly string _role = $"erpcore_unrefund_owner_{Guid.NewGuid():N}"[..32];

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
    public async Task A_refund_recorded_before_keeps_its_values_and_goes_through_both_ways()
    {
        await MigrateAsync(Before);
        await ExecuteAsync(RefundSql(Guid.CreateVersion7()));

        await MigrateAsync(target: null);
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM payments.refunds WHERE amount = 40.10 AND negated_amount = -40.10 AND reverses_refund_id IS NULL AND reason IS NULL"));

        await MigrateAsync(Before);
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM payments.refunds WHERE amount = 40.10"));
        Assert.Equal(0, await CountAsync(NewColumns));
    }

    [Fact]
    public async Task Down_stops_while_a_refund_is_undone()
    {
        var refund = Guid.CreateVersion7();
        await MigrateAsync(target: null);
        await ExecuteAsync(RefundSql(refund));
        await ExecuteAsync(
            $"""
             INSERT INTO payments.refunds (id, tenant_id, invoice_id, refund_date, method, amount, currency, created_at, created_by, reverses_refund_id, reason)
             SELECT gen_random_uuid(), tenant_id, invoice_id, refund_date, method, -amount, currency, now(), created_by, id, 'Typed twice' FROM payments.refunds WHERE id = '{refund}'
             """);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(Before));

        Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
        Assert.Contains("AddRefundReversal cannot be reverted", refused.MessageText, StringComparison.Ordinal);
        Assert.Equal(3, await CountAsync(NewColumns));
        Assert.Equal(2, await CountAsync("SELECT count(*) FROM payments.refunds"));
    }

    private static string RefundSql(Guid id) =>
        $"""
         INSERT INTO payments.refunds (id, tenant_id, invoice_id, refund_date, method, amount, currency, created_at, created_by)
         VALUES ('{id}', gen_random_uuid(), gen_random_uuid(), '2026-12-01', 'bank', 40.10, 'PLN', now(), gen_random_uuid())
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
