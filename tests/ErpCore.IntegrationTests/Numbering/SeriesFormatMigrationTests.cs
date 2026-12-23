using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Numbering.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace ErpCore.IntegrationTests.Numbering;

/// <summary>
/// <c>AddSeriesFormats</c> on a database that has counters (GH #771): it stops when a counter has a year the new check refuses, and its
/// Down stops while a catalog counter exists. It runs as the role that owns the tables and bypasses row-level security, as in production.
/// </summary>
public sealed class SeriesFormatMigrationTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Before = "20261124110123_InitialNumbering";

    private const string RolePassword = "probe";

    private readonly string _database = $"erpcore_formats_{Guid.NewGuid():N}";

    private readonly string _role = $"erpcore_formats_owner_{Guid.NewGuid():N}"[..32];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, $"CREATE ROLE {_role} WITH LOGIN PASSWORD '{RolePassword}' NOSUPERUSER BYPASSRLS NOCREATEDB NOCREATEROLE", Ct);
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
    public async Task ACounterWithAnOddYearStopsTheMigration()
    {
        await MigrateAsync(Before);
        await TestDatabase.SeedSeriesAsync(ConnectionString(), TenantId.New(), "FV", 1999, 4, Ct);
        await TestDatabase.SeedSeriesAsync(ConnectionString(), TenantId.New(), "FV", 2026, 7, Ct);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(target: null));

        Assert.Contains("1 rows of numbering.number_series have a year outside 2000-9999", refused.MessageText, StringComparison.Ordinal);
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM information_schema.tables WHERE table_schema = 'numbering' AND table_name = 'series_formats'"));
    }

    [Fact]
    public async Task DownStopsWhileACatalogCounterExists()
    {
        await MigrateAsync(Before);
        await TestDatabase.SeedSeriesAsync(ConnectionString(), TenantId.New(), "FV", 2026, 7, Ct);
        await MigrateAsync(target: null);
        await TestDatabase.SeedSeriesAsync(ConnectionString(), TenantId.New(), "PRODUCT", 0, 3, Ct);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(Before));
        Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM information_schema.tables WHERE table_schema = 'numbering' AND table_name = 'series_formats'"));

        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(ConnectionString(), Ct))
        {
            await TestDatabase.ExecuteAsync(owner, "DELETE FROM numbering.number_series WHERE year = 0", Ct);
        }

        await MigrateAsync(Before);
        Assert.Equal(0, await CountAsync("SELECT count(*) FROM information_schema.tables WHERE table_schema = 'numbering' AND table_name = 'series_formats'"));

        // The document counters went through both ways untouched.
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM numbering.number_series WHERE code = 'FV' AND year = 2026 AND last_value = 7"));
    }

    private async Task<long> CountAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(ConnectionString(), Ct);
        return await TestDatabase.CountAsync(owner, sql, Ct);
    }

    private async Task MigrateAsync(string? target)
    {
        var options = new DbContextOptionsBuilder<NumberingDbContext>();
        options.UseErpPostgres(ConnectionString(asRole: true), typeof(NumberingDbContext));
        await using var context = new NumberingDbContext(options.Options);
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
