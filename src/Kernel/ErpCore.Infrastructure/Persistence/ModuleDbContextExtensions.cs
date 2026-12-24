using ErpCore.Infrastructure.Auditing;
using ErpCore.Infrastructure.Configuration;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace ErpCore.Infrastructure.Persistence;

public static class ModuleDbContextExtensions
{
    /// <summary>Connections per process pool when <c>Database:MaximumPoolSize</c> is not set; see docs/self-hosting.md.</summary>
    public const int DefaultMaximumPoolSize = 25;

    /// <summary>
    /// Applies <c>Database:MaximumPoolSize</c> (the Npgsql <c>Maximum Pool Size</c>) to a connection string. The cap keeps
    /// every pool below PostgreSQL's <c>max_connections</c>, so callers queue instead of taking the server's last slots.
    /// </summary>
    public static string WithMaximumPoolSize(this string connectionString, IConfiguration configuration)
    {
        NpgsqlConnectionStringBuilder builder;
        try
        {
            // The first read of the string at start, ahead of RuntimeRoleCheck: the host turns this into one line and exit 1.
            builder = new NpgsqlConnectionStringBuilder(connectionString);
        }
        catch (ArgumentException)
        {
            // The driver's message quotes the word it stopped at, which can be a piece of a password holding ';', so neither it
            // nor its exception goes on. Both connection strings pass here, so the text names both.
            throw new ConfigurationErrorException(
                "A connection string is not valid: check ConnectionStrings:erpcore and ConnectionStrings:erpcore_migrations. " +
                "See docs/self-hosting.md#database-roles-and-connection-strings");
        }

        builder.MaxPoolSize = configuration.GetValue("Database:MaximumPoolSize", DefaultMaximumPoolSize);
        return builder.ConnectionString;
    }

    /// <summary>The one place that decides how EF Core talks to PostgreSQL: Npgsql with snake_case names.</summary>
    public static DbContextOptionsBuilder UseErpPostgres(this DbContextOptionsBuilder options, string connectionString, Type contextType) =>
        options
            .UseNpgsql(connectionString, npgsql => npgsql
                .MigrationsHistoryTable(MigrationsHistoryTableName(contextType), "public"))
            .UseSnakeCaseNamingConvention();

    /// <summary>
    /// The migrations history table of one module context, in the <c>public</c> schema: <c>__ef_history_&lt;module&gt;</c>.
    /// It lives outside the module schema so a module's own tables and its migration bookkeeping cannot collide.
    /// </summary>
    public static string MigrationsHistoryTableName(Type contextType)
    {
        const string suffix = "DbContext";
        if (!contextType.Name.EndsWith(suffix, StringComparison.Ordinal) || contextType.Name.Length == suffix.Length)
        {
            throw new InvalidOperationException($"{contextType.Name} must be named <Module>DbContext");
        }

        return "__ef_history_" + contextType.Name[..^suffix.Length].ToLowerInvariant();
    }

    /// <summary>
    /// Registers a module DbContext on the runtime connection (<c>ConnectionStrings:erpcore</c>) with the tenant interceptor and, unless
    /// <paramref name="audited"/> is false, the audit interceptor; plus its migrator and the system clock when no <see cref="IClock"/> is
    /// registered. Modules never call <c>AddDbContext</c> directly.
    /// </summary>
    public static IServiceCollection AddModuleDbContext<TContext>(
        this IServiceCollection services,
        IConfiguration configuration,
        bool audited = true)
        where TContext : DbContext
    {
        services.TryAddSingleton<IClock, SystemClock>();
        services.TryAddScoped<TenantContext>();
        services.TryAddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.TryAddScoped<TenantConnectionInterceptor>();
        services.TryAddScoped<AuditSaveChangesInterceptor>();

        // The runtime connection is fixed when the host is built. Its connection string must not be read per scope: a value read then
        // can change under a running host (the environment provider is live), and integration tests run several hosts in one process.
        var connectionString = (configuration.GetConnectionString(ConnectionStringNames.Runtime)
                ?? throw new InvalidOperationException("ConnectionStrings:erpcore is required"))
            .WithMaximumPoolSize(configuration);

        // A multiplexed connection is not pinned to one server session, so the company set on open (TenantConnectionInterceptor), a
        // transaction and the session lock that holds an Idempotency-Key could each land on a different backend.
        if (new NpgsqlConnectionStringBuilder(connectionString).Multiplexing)
        {
            throw new InvalidOperationException(
                "ConnectionStrings:erpcore must not set Multiplexing=true: the company setting and the idempotency lock need one session per connection.");
        }

        // The interceptor is not a singleton interceptor, so one instance per scope does not multiply EF's internal service providers.
        services.AddDbContext<TContext>((sp, options) => options
            .UseErpPostgres(connectionString, typeof(TContext))
            .AddInterceptors(Interceptors(sp)));

        services.AddSingleton<IModuleMigrator>(new ModuleMigrator<TContext>());
        return services;

        // The audit interceptor is added unless the context opts out (the Audit module's own context does, or it would audit itself).
        IInterceptor[] Interceptors(IServiceProvider provider) =>
            audited
                ? [provider.GetRequiredService<TenantConnectionInterceptor>(), provider.GetRequiredService<AuditSaveChangesInterceptor>()]
                : [provider.GetRequiredService<TenantConnectionInterceptor>()];
    }
}
