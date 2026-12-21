using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Wolverine.RDBMS;

namespace ErpCore.IntegrationTests.Api;

/// <summary>
/// PostgreSQL's default <c>max_connections</c> is 100 with three slots reserved for superusers. Every pool the process
/// opens (EF and Wolverine on the runtime role, migrations on the owner role) must stay below that, or callers fail with
/// <c>53300</c> instead of waiting for a connection.
/// </summary>
public sealed class ConnectionPoolTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private ApiFactory _factory = null!;

    public ValueTask InitializeAsync()
    {
        _factory = new ApiFactory(postgres, ApiFactory.EmptyPluginsDirectory());
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public void Every_npgsql_pool_in_the_process_is_bounded()
    {
        var provider = _factory.Services;
        var configuration = provider.GetRequiredService<IConfiguration>();
        var maximum = configuration.GetValue("Database:MaximumPoolSize", ModuleDbContextExtensions.DefaultMaximumPoolSize);

        // EF: every module context is registered on the same runtime string, so Npgsql pools them together.
        using var scope = provider.CreateScope();
        var runtimeStrings = ModuleContextTypes()
            .Select(type => ((DbContext)scope.ServiceProvider.GetRequiredService(type)).Database.GetConnectionString())
            .Distinct(StringComparer.Ordinal)
            .ToList();
        Assert.Single(runtimeStrings);
        Assert.Equal(maximum, new NpgsqlConnectionStringBuilder(runtimeStrings[0]).MaxPoolSize);

        // Wolverine owns a data source built from DatabaseSettings, separate from EF's pool.
        var settings = provider.GetRequiredService<DatabaseSettings>();
        Assert.NotNull(settings.ConnectionString);
        Assert.Equal(maximum, new NpgsqlConnectionStringBuilder(settings.ConnectionString).MaxPoolSize);

        // Each module's key sweeper opens runtime connections of its own; the same cap keeps them in the bounded runtime pool.
        var sweepers = provider.GetServices<IExpiredIdempotencySweeper>().OfType<IdempotencySweeper>().ToList();
        Assert.NotEmpty(sweepers);
        Assert.All(sweepers, sweeper => Assert.Equal(maximum, new NpgsqlConnectionStringBuilder(sweeper.ConnectionString).MaxPoolSize));

        // Migrations run as the owner role, in their own bounded pool.
        Assert.Equal(maximum, new NpgsqlConnectionStringBuilder(DatabaseMigrator.MigrationsConnectionString(configuration)).MaxPoolSize);
    }

    private static IEnumerable<Type> ModuleContextTypes() =>
        AppDomain.CurrentDomain.GetAssemblies()
            .Where(assembly => assembly.GetName().Name is { } name
                && name.StartsWith("ErpCore.Modules.", StringComparison.Ordinal)
                && !name.EndsWith(".Contracts", StringComparison.Ordinal))
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => !type.IsAbstract && typeof(DbContext).IsAssignableFrom(type));
}
