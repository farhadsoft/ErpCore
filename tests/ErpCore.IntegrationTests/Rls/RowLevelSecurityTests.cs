using ErpCore.Infrastructure.Persistence;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Numbering.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ErpCore.IntegrationTests.Rls;

public sealed class RowLevelSecurityTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task A_tenant_sees_only_its_own_rows()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (tenantA, tenantB, code) = (TenantId.New(), TenantId.New(), $"RLS{Guid.NewGuid():N}"[..16]);
        await TestDatabase.SeedSeriesAsync(postgres.MigrationsConnectionString, tenantA, code, 2026, 0, cancellationToken);
        await TestDatabase.SeedSeriesAsync(postgres.MigrationsConnectionString, tenantB, code, 2026, 0, cancellationToken);

        await using var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenantA, cancellationToken);
        await using var command = new NpgsqlCommand("SELECT tenant_id FROM numbering.number_series WHERE code = @code", connection);
        command.Parameters.AddWithValue("code", code);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        Assert.True(await reader.ReadAsync(cancellationToken));
        Assert.Equal(tenantA.Value, reader.GetGuid(0));
        Assert.False(await reader.ReadAsync(cancellationToken));
    }

    [Fact]
    public async Task A_tenant_cannot_write_a_row_for_another_tenant()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (tenantA, tenantB) = (TenantId.New(), TenantId.New());
        await using var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenantA, cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO numbering.number_series (id, tenant_id, code, prefix, year, last_value)
            VALUES (@id, @tenant, 'CROSS', 'CROSS', 2026, 0)
            """,
            connection);
        command.Parameters.AddWithValue("id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("tenant", tenantB.Value);

        var failure = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(cancellationToken));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, failure.SqlState);
    }

    [Fact]
    public async Task Without_a_tenant_no_rows_are_visible()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var code = $"NOTENANT{Guid.NewGuid():N}"[..16];
        await TestDatabase.SeedSeriesAsync(postgres.MigrationsConnectionString, TenantId.New(), code, 2026, 0, cancellationToken);

        await using var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant: null, cancellationToken);

        Assert.Equal(0, await TestDatabase.CountSeriesAsync(connection, code, cancellationToken));
    }

    [Fact]
    public async Task The_interceptor_publishes_the_tenant_to_every_context_query()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (tenantA, tenantB, code) = (TenantId.New(), TenantId.New(), $"EF{Guid.NewGuid():N}"[..16]);
        await TestDatabase.SeedSeriesAsync(postgres.MigrationsConnectionString, tenantA, code, 2026, 0, cancellationToken);
        await TestDatabase.SeedSeriesAsync(postgres.MigrationsConnectionString, tenantB, code, 2026, 0, cancellationToken);
        await using var provider = BuildProvider(postgres.AppConnectionString);

        var seenByA = await CountAsTenantAsync(provider, tenantA, code, cancellationToken);
        var seenByB = await CountAsTenantAsync(provider, tenantB, code, cancellationToken);
        var seenByNobody = await CountAsTenantAsync(provider, tenant: null, code, cancellationToken);

        Assert.Equal((1, 1, 0), (seenByA, seenByB, seenByNobody));
    }

    [Fact]
    public async Task A_pooled_connection_never_carries_the_previous_tenant()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (tenantA, code) = (TenantId.New(), $"POOL{Guid.NewGuid():N}"[..16]);
        await TestDatabase.SeedSeriesAsync(postgres.MigrationsConnectionString, tenantA, code, 2026, 0, cancellationToken);

        // One physical connection, and Npgsql's own reset-on-close disabled: only the interceptor's reset can clear the tenant.
        // The context applies Database:MaximumPoolSize to the string, so the pool is pinned there too; otherwise EF would use a
        // pool of its own and the plain connection below would never meet the connection EF used.
        var pinned = new NpgsqlConnectionStringBuilder(postgres.AppConnectionString)
        {
            MaxPoolSize = 1,
            NoResetOnClose = true,
        }.ConnectionString;
        await using var provider = BuildProvider(pinned, maximumPoolSize: 1);

        Assert.Equal(1, await CountAsTenantAsync(provider, tenantA, code, cancellationToken));

        // The same physical connection, used by code that does not go through the interceptor and has no tenant.
        await using var plain = new NpgsqlConnection(pinned);
        await plain.OpenAsync(cancellationToken);
        Assert.Equal(0, await TestDatabase.CountSeriesAsync(plain, code, cancellationToken));
    }

    [Fact]
    public void A_multiplexed_runtime_connection_is_refused_at_startup()
    {
        // Multiplexing hands each command to any free backend: the company set on open, a transaction and an Idempotency-Key's
        // session lock would no longer share one session.
        var multiplexed = new NpgsqlConnectionStringBuilder(postgres.AppConnectionString) { Multiplexing = true }.ConnectionString;

        var refused = Assert.Throws<InvalidOperationException>(
            () => new ServiceCollection().AddModuleDbContext<NumberingDbContext>(postgres.BuildConfiguration(multiplexed)));

        Assert.Contains("Multiplexing", refused.Message, StringComparison.Ordinal);
    }

    private ServiceProvider BuildProvider(string runtimeConnectionString, int? maximumPoolSize = null)
    {
        var services = new ServiceCollection();
        services.AddModuleDbContext<NumberingDbContext>(postgres.BuildConfiguration(runtimeConnectionString, maximumPoolSize));
        return services.BuildServiceProvider();
    }

    private static async Task<int> CountAsTenantAsync(ServiceProvider provider, TenantId? tenant, string code, CancellationToken cancellationToken)
    {
        await using var scope = provider.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = tenant;
        var context = scope.ServiceProvider.GetRequiredService<NumberingDbContext>();
        return await context.NumberSeries.CountAsync(s => s.Code == code, cancellationToken);
    }
}
