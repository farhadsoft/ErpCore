using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Payments.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// <c>AddTillCounts</c> both ways, and what its tables refuse whoever writes to them. It runs as the role that owns the tables and
/// bypasses row-level security, as in production.
/// </summary>
public sealed class TillCountMigrationTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Before = "20261227034710_AddPaymentsDateIndex";

    private const string TillCounts = "20261230000500_AddTillCounts";

    private const string Tables =
        "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'payments' AND table_name IN ('till_counts', 'till_count_reasons')";

    private const string RolePassword = "probe";

    private readonly string _database = $"erpcore_count_{Guid.NewGuid():N}";

    private readonly string _role = $"erpcore_count_owner_{Guid.NewGuid():N}"[..32];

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
    public async Task The_two_tables_come_with_the_upgrade_and_go_with_its_down_while_nothing_is_counted()
    {
        await MigrateAsync(Before);
        Assert.Equal(0, await CountAsync(Tables));

        await MigrateAsync(TillCounts);
        Assert.Equal(2, await CountAsync(Tables));

        await MigrateAsync(Before);
        Assert.Equal(0, await CountAsync(Tables));
    }

    [Fact]
    public async Task Down_stops_while_a_count_is_recorded()
    {
        await MigrateAsync(TillCounts);
        await ExecuteAsync(Count("gen_random_uuid()", "gen_random_uuid()"));

        var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(Before));

        Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
        Assert.Contains("AddTillCounts cannot be reverted", refused.MessageText, StringComparison.Ordinal);
        Assert.Equal(2, await CountAsync(Tables));
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM payments.till_counts"));
    }

    [Theory]
    [InlineData("ck_till_counts_counted", "-0.01", "NULL", "NULL")]
    [InlineData("ck_till_counts_shop", "1.00", "gen_random_uuid()", "NULL")]
    [InlineData("ck_till_counts_shop", "1.00", "NULL", "'Shop'")]
    public async Task A_count_is_zero_or_more_and_keeps_its_shop_with_its_name(string constraint, string counted, string shop, string shopName)
    {
        await MigrateAsync(TillCounts);

        var refused = await Assert.ThrowsAsync<PostgresException>(
            () => ExecuteAsync(Count("gen_random_uuid()", "gen_random_uuid()", counted, shop, shopName)));

        Assert.Equal(constraint, refused.ConstraintName);
    }

    [Fact]
    public async Task A_reason_is_one_line_about_a_count_of_its_own_company_and_there_is_one()
    {
        await MigrateAsync(TillCounts);
        var (tenant, count) = ($"'{Guid.NewGuid()}'", $"'{Guid.NewGuid()}'");
        await ExecuteAsync(Count(count, tenant));

        await RefusedAsync("fk_till_count_reasons_count", "gen_random_uuid()", count, "'Change'");
        await RefusedAsync("fk_till_count_reasons_count", tenant, "gen_random_uuid()", "'Change'");
        await RefusedAsync("ck_till_count_reasons_reason", tenant, count, "'  '");
        await RefusedAsync("ck_till_count_reasons_reason", tenant, count, @"E'two\nlines'");

        await ExecuteAsync(Reason(tenant, count, "'Change'"));
        await RefusedAsync("ux_till_count_reasons_one_per_count", tenant, count, "'Change'");
    }

    private async Task RefusedAsync(string constraint, string tenant, string count, string reason)
    {
        var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(Reason(tenant, count, reason)));
        Assert.Equal(constraint, refused.ConstraintName);
    }

    /// <summary>The program may expect less than nothing: more was paid out than ever came in.</summary>
    private static string Count(string id, string tenant, string counted = "0", string shop = "NULL", string shopName = "NULL") =>
        $"""
         INSERT INTO payments.till_counts
           (id, tenant_id, warehouse_id, warehouse_name, date, counted, expected, currency, created_at, created_by)
         VALUES ({id}, {tenant}, {shop}, {shopName}, '2026-12-01', {counted}, -5.00, 'AZN', now(), gen_random_uuid())
         """;

    private static string Reason(string tenant, string count, string reason) =>
        $"""
         INSERT INTO payments.till_count_reasons (id, tenant_id, count_id, reason, created_at, created_by)
         VALUES (gen_random_uuid(), {tenant}, {count}, {reason}, now(), gen_random_uuid())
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
