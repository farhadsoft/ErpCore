using System.Globalization;
using System.Reflection;
using ErpCore.Infrastructure.Modules;
using ErpCore.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace ErpCore.IntegrationTests;

/// <summary>
/// A database of its own for one test class, copied from the run's migrated template (<see cref="PostgresServer"/>) and
/// dropped when the class is done, so no class sees another class's rows, tables or locks. The role setup is production's
/// (deploy/postgres/init/01-roles.sql): the runtime role <c>erpcore_app</c> is neither superuser nor table owner, and the schema
/// <c>wolverine</c> belongs to it.
/// </summary>
public sealed class PostgresFixture(PostgresServer server) : IAsyncLifetime
{
    public const string AppRole = "erpcore_app";

    internal const string AppPassword = "erpcore_app_test";

    private readonly string _databaseName = $"erpcore_test_{Guid.NewGuid():N}";

    private bool _created;

    /// <summary>Superuser (and therefore table owner) connection; bypasses RLS. For seeding and migrations only.</summary>
    public string MigrationsConnectionString { get; private set; } = string.Empty;

    /// <summary>The runtime connection: role <c>erpcore_app</c>.</summary>
    public string AppConnectionString { get; private set; } = string.Empty;

    /// <summary>Configuration with both connection strings, as the host would read it.</summary>
    public IConfiguration Configuration { get; private set; } = new ConfigurationBuilder().Build();

    public async ValueTask InitializeAsync()
    {
        await PostgresServer.ExecuteAsync(server.AdminConnectionString, $"""CREATE DATABASE "{_databaseName}" TEMPLATE "{server.TemplateName}" """);
        _created = true;

        MigrationsConnectionString = new NpgsqlConnectionStringBuilder(server.AdminConnectionString)
        {
            Database = _databaseName,
        }.ConnectionString;
        AppConnectionString = new NpgsqlConnectionStringBuilder(server.AdminConnectionString)
        {
            Database = _databaseName,
            Username = AppRole,
            Password = AppPassword,
            // 200 concurrent callers must queue for a connection, not open more than the server allows: two classes side by side
            // stay well inside max_connections=300.
            MaxPoolSize = 50,
        }.ConnectionString;

        // A database grant is not copied from the template.
        await PostgresServer.ExecuteAsync(MigrationsConnectionString, $"""GRANT CONNECT ON DATABASE "{_databaseName}" TO {AppRole}""");

        Configuration = BuildConfiguration(AppConnectionString);
    }

    public async ValueTask DisposeAsync()
    {
        // Only this class's pools: clearing every pool would close connections other classes are using.
        NpgsqlConnection.ClearPool(new NpgsqlConnection(AppConnectionString));
        NpgsqlConnection.ClearPool(new NpgsqlConnection(MigrationsConnectionString));
        if (_created)
        {
            await PostgresServer.ExecuteAsync(server.AdminConnectionString, $"""DROP DATABASE IF EXISTS "{_databaseName}" WITH (FORCE)""");
        }
    }

    /// <summary>
    /// Configuration as the host reads it, with the runtime connection string replaceable (for example to tune the pool).
    /// A module context applies <c>Database:MaximumPoolSize</c> to the connection string, replacing the <c>Max Pool Size</c> inside it,
    /// so a test that pins one physical connection sets <paramref name="maximumPoolSize"/> here as well.
    /// </summary>
    public IConfiguration BuildConfiguration(string runtimeConnectionString, int? maximumPoolSize = null) =>
        CreateConfiguration(runtimeConnectionString, MigrationsConnectionString, maximumPoolSize);

    internal static IConfiguration CreateConfiguration(string runtimeConnectionString, string migrationsConnectionString, int? maximumPoolSize) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"ConnectionStrings:{ConnectionStringNames.Runtime}"] = runtimeConnectionString,
                [$"ConnectionStrings:{ConnectionStringNames.Migrations}"] = migrationsConnectionString,
                ["Database:MaximumPoolSize"] = maximumPoolSize?.ToString(CultureInfo.InvariantCulture),
            })
            .Build();

    /// <summary>
    /// Every module the host registers, found the way the architecture tests find them: by assembly name in the output
    /// directory. A new module's migrations run in the fixture without editing this file. The order is ordinal by file name, not the
    /// file system's, so every run migrates the modules in the same order (see
    /// <see cref="NonSuperuserOwnerTests.An_owner_that_cannot_take_the_custodian_roles_fails_without_a_half_migrated_module"/>).
    /// </summary>
    internal static IModule[] CreateModules() =>
        [.. Directory.GetFiles(AppContext.BaseDirectory, "ErpCore.Modules.*.dll")
            .Where(path => !path.EndsWith(".Contracts.dll", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(path => Assembly.Load(Path.GetFileNameWithoutExtension(path)))
            .SelectMany(assembly => assembly.GetExportedTypes())
            .Where(type => type is { IsAbstract: false, IsInterface: false } && typeof(IModule).IsAssignableFrom(type))
            .Select(type => (IModule)Activator.CreateInstance(type)!)];
}
