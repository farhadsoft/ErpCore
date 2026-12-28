using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ErpCore.Infrastructure.Persistence;

public static class DatabaseMigrator
{
    /// <summary>Runs the migrations of every registered module context over the owner connection (<c>ConnectionStrings:erpcore_migrations</c>).</summary>
    public static async Task MigrateAllAsync(
        IServiceProvider services,
        IConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        var connectionString = MigrationsConnectionString(configuration);
        await RequireRlsBypassAsync(connectionString, cancellationToken);

        foreach (var migrator in services.GetServices<IModuleMigrator>())
        {
            await migrator.MigrateAsync(connectionString, cancellationToken);
        }
    }

    /// <summary>Runs one <see cref="IOwnerCommand"/> over the same owner connection; it too must see every company's rows.</summary>
    public static async Task RunAsync(IOwnerCommand command, IConfiguration configuration, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var connectionString = MigrationsConnectionString(configuration);
        await RequireRlsBypassAsync(connectionString, cancellationToken);
        await command.RunAsync(connectionString, cancellationToken);
    }

    /// <summary>
    /// Refuses a migrations role that row-level security filters. The permission grants hand a new module's permissions to every
    /// existing company through <c>INSERT … SELECT FROM identity.tenant_roles</c>, and that table is <c>FORCE ROW LEVEL SECURITY</c>
    /// (see <see cref="RlsSql.EnableFor"/>): a role that is neither superuser nor <c>BYPASSRLS</c> reads no rows with no company set,
    /// inserts nothing, and reports success.
    /// </summary>
    private static async Task RequireRlsBypassAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT rolsuper OR rolbypassrls FROM pg_roles WHERE rolname = current_user",
            connection);

        if (await command.ExecuteScalarAsync(cancellationToken) is not true)
        {
            throw new InvalidOperationException(
                "migrations require a role that bypasses row-level security: the permission grants read every company's rows through "
                + "identity.tenant_roles, which is FORCE RLS, so an ordinary owner would silently grant nothing");
        }
    }

    /// <summary>The owner connection string with the same pool cap as the runtime connection; see docs/self-hosting.md.</summary>
    internal static string MigrationsConnectionString(IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringNames.Migrations);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("ConnectionStrings:erpcore_migrations is required for migrations");
        }

        return connectionString.WithMaximumPoolSize(configuration);
    }
}
