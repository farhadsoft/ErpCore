using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Payments.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// <c>AddDebtPayments</c> on a database that has payments (ERPCO-683): a payment and its undo stay linked both ways, and its Down stops
/// while an old debt has a payment. It runs as the role that owns the tables and bypasses row-level security, as in production.
/// </summary>
public sealed class DebtPaymentMigrationTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Before = "20261226064807_AddCustomerOpeningDebts";

    private const string NewColumns =
        "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'payments' AND table_name = 'payments' AND column_name IN ('opening_debt_id', 'document_id', 'is_old_debt')";

    private const string RolePassword = "probe";

    private readonly string _database = $"erpcore_debtpay_{Guid.NewGuid():N}";

    private readonly string _role = $"erpcore_debtpay_owner_{Guid.NewGuid():N}"[..32];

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
    public async Task An_invoice_payment_and_its_undo_stay_linked_both_ways()
    {
        var payment = Guid.CreateVersion7();
        await MigrateAsync(Before);
        await ExecuteAsync(PaymentSql(payment));
        await ExecuteAsync(UndoSql(payment));

        await MigrateAsync(target: null);
        Assert.Equal(2, await CountAsync("SELECT count(*) FROM payments.payments WHERE document_id = invoice_id AND NOT is_old_debt AND opening_debt_id IS NULL"));

        await MigrateAsync(Before);
        Assert.Equal(2, await CountAsync("SELECT count(*) FROM payments.payments"));
        Assert.Equal(0, await CountAsync(NewColumns));
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM pg_constraint WHERE conname = 'fk_payments_reverses'"));
    }

    [Fact]
    public async Task Down_stops_while_an_old_debt_has_a_payment()
    {
        var debt = Guid.CreateVersion7();
        var tenant = Guid.CreateVersion7();
        await MigrateAsync(target: null);
        await ExecuteAsync(
            $"""
             INSERT INTO payments.customer_opening_debts
               (id, tenant_id, customer_id, old_number, document_date, amount, currency, entry_date, created_at, created_by)
             VALUES ('{debt}', '{tenant}', gen_random_uuid(), 'N', '2026-11-01', 100.00, 'AZN', '2026-12-01', now(), gen_random_uuid())
             """);
        await ExecuteAsync(
            $"""
             INSERT INTO payments.payments (id, tenant_id, opening_debt_id, payment_date, method, amount, currency, created_at)
             VALUES (gen_random_uuid(), '{tenant}', '{debt}', '2026-12-01', 'bank', 40.10, 'AZN', now())
             """);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(Before));

        Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
        Assert.Contains("AddDebtPayments cannot be reverted", refused.MessageText, StringComparison.Ordinal);
        Assert.Equal(3, await CountAsync(NewColumns));
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM payments.payments"));
    }

    private static string PaymentSql(Guid id) =>
        $"""
         INSERT INTO payments.payments (id, tenant_id, invoice_id, payment_date, method, amount, currency, created_at)
         VALUES ('{id}', gen_random_uuid(), gen_random_uuid(), '2026-12-01', 'bank', 40.10, 'PLN', now())
         """;

    private static string UndoSql(Guid payment) =>
        $"""
         INSERT INTO payments.payments (id, tenant_id, invoice_id, payment_date, method, amount, currency, created_at, reverses_payment_id, reason)
         SELECT gen_random_uuid(), tenant_id, invoice_id, payment_date, method, -amount, currency, now(), id, 'Typed twice' FROM payments.payments WHERE id = '{payment}'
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
