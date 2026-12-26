using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Payments.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// <c>AddMoneyOpenings</c> both ways, and what its table refuses: its Down drops the two tables only while no figure is recorded. It runs as the role that owns the
/// tables and bypasses row-level security, as in production.
/// </summary>
public sealed class MoneyOpeningMigrationTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Before = "20261225120348_AddOrderAdvances";

    private const string MoneyOpenings = "20261225154953_AddMoneyOpenings";

    private const string Tables =
        "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'payments' AND table_name IN ('money_openings', 'money_starts')";

    private const string RolePassword = "probe";

    private readonly string _database = $"erpcore_opening_{Guid.NewGuid():N}";

    private readonly string _role = $"erpcore_opening_owner_{Guid.NewGuid():N}"[..32];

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
    public async Task The_two_tables_come_with_the_upgrade_and_go_with_its_down_while_no_figure_is_recorded()
    {
        await MigrateAsync(Before);
        Assert.Equal(0, await CountAsync(Tables));

        await MigrateAsync(MoneyOpenings);
        Assert.Equal(2, await CountAsync(Tables));

        // The date alone is a setting and does not stop the way back.
        await ExecuteAsync(
            "INSERT INTO payments.money_starts (id, tenant_id, start_date, set_at, set_by) VALUES (gen_random_uuid(), gen_random_uuid(), '2026-12-01', now(), gen_random_uuid())");
        await MigrateAsync(Before);
        Assert.Equal(0, await CountAsync(Tables));
    }

    [Fact]
    public async Task Down_stops_while_a_figure_is_recorded()
    {
        await MigrateAsync(MoneyOpenings);
        await ExecuteAsync(Row("gen_random_uuid()", "gen_random_uuid()"));

        var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(Before));

        Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
        Assert.Contains("AddMoneyOpenings cannot be reverted", refused.MessageText, StringComparison.Ordinal);
        Assert.Equal(2, await CountAsync(Tables));
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM payments.money_openings"));
    }

    /// <summary>What the table refuses whoever writes to it: every row here differs from an accepted one in one thing.</summary>
    [Theory]
    [InlineData("fk_money_openings_reverses", "bank", "2026-12-01", "-40.00", "'Typed wrong'")]
    [InlineData("fk_money_openings_reverses", "bank", "2026-12-02", "-40.10", "'Typed wrong'")]
    [InlineData("fk_money_openings_reverses", "cash", "2026-12-01", "-40.10", "'Typed wrong'")]
    [InlineData("ck_money_openings_reversal", "bank", "2026-12-01", "40.10", "'Typed wrong'")]
    [InlineData("ck_money_openings_reversal", "bank", "2026-12-01", "-40.10", "NULL")]
    public async Task A_reversal_is_the_opposite_of_its_own_figure(string constraint, string method, string date, string amount, string reason)
    {
        await MigrateAsync(MoneyOpenings);
        var (tenant, opening) = ($"'{Guid.NewGuid()}'", $"'{Guid.NewGuid()}'");
        await ExecuteAsync(Row(opening, tenant));

        var refused = await Assert.ThrowsAsync<PostgresException>(
            () => ExecuteAsync(Row("gen_random_uuid()", tenant, method, date, amount, opening, reason)));
        Assert.Equal(constraint, refused.ConstraintName);

        await ExecuteAsync(Row("gen_random_uuid()", tenant, amount: "-40.10", reverses: opening, reason: "'Typed wrong'"));
        var twice = await Assert.ThrowsAsync<PostgresException>(
            () => ExecuteAsync(Row("gen_random_uuid()", tenant, amount: "-40.10", reverses: opening, reason: "'Typed wrong'")));
        Assert.Equal("ux_money_openings_one_reversal", twice.ConstraintName);
    }

    [Theory]
    [InlineData("ck_money_openings_reversal", "bank", "-0.01", "NULL", "NULL")]
    [InlineData("ck_money_openings_method", "card", "1.00", "NULL", "NULL")]
    [InlineData("ck_money_openings_shop", "bank", "1.00", "gen_random_uuid()", "'Shop'")]
    [InlineData("ck_money_openings_shop", "cash", "1.00", "gen_random_uuid()", "NULL")]
    public async Task A_figure_is_cash_of_a_till_or_money_in_the_bank(string constraint, string method, string amount, string shop, string shopName)
    {
        await MigrateAsync(MoneyOpenings);

        var refused = await Assert.ThrowsAsync<PostgresException>(
            () => ExecuteAsync(Row("gen_random_uuid()", "gen_random_uuid()", method, amount: amount, shop: shop, shopName: shopName)));

        Assert.Equal(constraint, refused.ConstraintName);
    }

    private static string Row(
        string id,
        string tenant,
        string method = "bank",
        string date = "2026-12-01",
        string amount = "40.10",
        string reverses = "NULL",
        string reason = "NULL",
        string shop = "NULL",
        string shopName = "NULL") =>
        $"""
         INSERT INTO payments.money_openings
           (id, tenant_id, method, date, amount, currency, reverses_id, reason, warehouse_id, warehouse_name, created_at, created_by)
         VALUES ({id}, {tenant}, '{method}', '{date}', {amount}, 'AZN', {reverses}, {reason}, {shop}, {shopName}, now(), gen_random_uuid())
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
