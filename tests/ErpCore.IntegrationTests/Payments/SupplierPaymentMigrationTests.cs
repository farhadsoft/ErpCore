using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Payments.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// <c>AddSupplierPayments</c> both ways: money recorded before it stays as it was, and its Down runs only while no supplier was paid and
/// no opening debt was written. It runs as the role that owns the tables and bypasses row-level security, as in production.
/// </summary>
public sealed class SupplierPaymentMigrationTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Before = "20261226054214_AddMoneyMoves";

    private const string SupplierPayments = "20261226095055_AddSupplierPayments";

    private const string Table = "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'payments' AND table_name = 'supplier_opening_debts'";

    private const string Rows = "SELECT count(*) FROM payments.money_out";

    private const string Tenant = "'0199f000-0000-7000-8000-000000000001'";

    private const string RolePassword = "probe";

    private readonly string _database = $"erpcore_supplier_{Guid.NewGuid():N}";

    private readonly string _role = $"erpcore_supplier_owner_{Guid.NewGuid():N}"[..36];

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
    public async Task Money_moved_before_lives_through_the_upgrade_and_its_down()
    {
        await MigrateAsync(Before);
        await ExecuteAsync(Row("owner_in", "SP/2026/0001"));

        await MigrateAsync(SupplierPayments);
        Assert.Equal((1, 1), (await CountAsync(Table), await CountAsync(Rows)));

        await MigrateAsync(Before);
        Assert.Equal((0, 1), (await CountAsync(Table), await CountAsync(Rows)));
        var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(Payment));
        Assert.Equal("ck_money_out_kind", refused.ConstraintName);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Down_stops_while_a_supplier_was_paid_or_an_opening_debt_was_written(bool paid)
    {
        await MigrateAsync(SupplierPayments);
        await ExecuteAsync(paid
            ? Payment
            : $"""
               INSERT INTO payments.supplier_opening_debts (id, tenant_id, supplier_id, amount, currency, entry_date, created_at, created_by)
               VALUES (gen_random_uuid(), {Tenant}, gen_random_uuid(), 10.00, 'AZN', '2026-12-23', now(), gen_random_uuid())
               """);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(Before));

        Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
        Assert.Contains("AddSupplierPayments cannot be reverted", refused.MessageText, StringComparison.Ordinal);
        Assert.Equal((1, 1), (await CountAsync(Table), await CountAsync(paid ? Rows : "SELECT count(*) FROM payments.supplier_opening_debts")));
    }

    private static string Payment => Row("supplier", "TO/2026/0001", ", supplier_id, supplier_name", ", gen_random_uuid(), 'Alfa MMC'");

    private static string Row(string kind, string number, string columns = "", string values = "") =>
        $"""
         INSERT INTO payments.money_out
           (id, tenant_id, kind, number, date, method, amount, currency, employee_id, employee_name, created_at, created_by{columns})
         VALUES (gen_random_uuid(), {Tenant}, '{kind}', '{number}', '2026-12-23', 'cash', 10.00, 'AZN',
           gen_random_uuid(), 'Aysel', now(), gen_random_uuid(){values})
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
