using System.Globalization;
using System.Text;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ErpCore.IntegrationTests.Identity;

/// <summary>
/// The data-only migrations that hand a module's permissions to the starter roles must reach a database that already holds companies,
/// not only one they create themselves. Each test migrates to the revision before the grant, seeds two companies with the
/// starter roles plus one role the migration does not know, migrates to latest, and reads what each role ended up with.
/// </summary>
public sealed class PermissionGrantMigrationTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string BeforeReportingGrant = "20261128212538_GrantSalesCreditPermission";

    private const string BeforePaymentsGrant = "20261128105003_GrantLedgerPermissions";

    private const string GrantRoleRefusal = "migrations require a role that bypasses row-level security";

    private const string ProbePassword = "probe";

    private static readonly string[] StarterRoles = ["Accountant", "Sales", "Warehouse"];

    private static readonly string[] Countries = ["PL", "DE"];

    private static readonly string[] Currencies = ["PLN", "EUR"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reporting_permissions_reach_the_starter_roles_of_every_existing_company()
    {
        var database = await CreateDatabaseAsync();
        try
        {
            await MigrateAsync(database, BeforeReportingGrant);
            var tenants = await SeedCompaniesAsync(database);
            await MigrateAsync(database, target: null);

            var granted = await ReadPermissionsAsync(database);

            foreach (var tenant in tenants)
            {
                Assert.Equal(
                    ["reporting.dashboard", "reporting.export", "reporting.receivables", "reporting.sales", "reporting.stock"],
                    Permissions(granted, tenant, "Accountant", "reporting."));
                Assert.Equal(["reporting.dashboard", "reporting.sales"], Permissions(granted, tenant, "Sales", "reporting."));
                Assert.Empty(Permissions(granted, tenant, "Warehouse", "reporting."));
            }
        }
        finally
        {
            await DropDatabaseAsync(database);
        }
    }

    [Fact]
    public async Task Payments_permissions_reach_the_starter_roles_of_every_existing_company()
    {
        var database = await CreateDatabaseAsync();
        try
        {
            await MigrateAsync(database, BeforePaymentsGrant);
            var tenants = await SeedCompaniesAsync(database);
            await MigrateAsync(database, target: null);

            var granted = await ReadPermissionsAsync(database);

            foreach (var tenant in tenants)
            {
                Assert.Equal(["payments.read", "payments.write"], Permissions(granted, tenant, "Accountant", "payments."));
                Assert.Equal(["payments.read"], Permissions(granted, tenant, "Sales", "payments."));
                Assert.Empty(Permissions(granted, tenant, "Warehouse", "payments."));
            }
        }
        finally
        {
            await DropDatabaseAsync(database);
        }
    }

    [Fact]
    public async Task A_non_superuser_owner_migrates_the_reporting_grant_into_nothing()
    {
        // The failure the guard in DatabaseMigrator prevents, shown without it: FORCE RLS filters the table's own owner, so the
        // grant's SELECT reads no company, inserts nothing, and the migration still records itself as applied. Only a role that
        // bypasses RLS (superuser or BYPASSRLS) sees every company's roles.
        var role = await CreateRoleAsync();
        var database = await CreateDatabaseAsync(role);
        try
        {
            await MigrateAsync(database, BeforeReportingGrant, role);
            await SeedCompaniesAsync(database, role);
            await MigrateAsync(database, target: null, role);

            var granted = await ReadPermissionsAsync(database);

            Assert.True(await ScalarBooleanAsync(DatabaseConnection(database), """
                SELECT EXISTS (SELECT 1 FROM public.__ef_history_identity
                                WHERE migration_id = '20261129190000_GrantReportingPermissions')
                """));
            Assert.DoesNotContain(granted, row => row.Permission.StartsWith("reporting.", StringComparison.Ordinal));
        }
        finally
        {
            await DropDatabaseAsync(database);
            await DropRoleAsync(role);
        }
    }

    [Fact]
    public async Task Migrations_refuse_a_role_that_row_level_security_filters()
    {
        var role = await CreateRoleAsync();
        var database = await CreateDatabaseAsync(role);
        try
        {
            var configuration = Configuration(new NpgsqlConnectionStringBuilder(DatabaseConnection(database))
            {
                Username = role,
                Password = ProbePassword,
            }.ConnectionString);

            var services = new ServiceCollection();
            foreach (var module in PostgresFixture.CreateModules())
            {
                module.Register(services, configuration);
            }

            await using var provider = services.BuildServiceProvider();

            var refused = await Assert.ThrowsAsync<InvalidOperationException>(
                () => DatabaseMigrator.MigrateAllAsync(provider, configuration, Ct));

            Assert.StartsWith(GrantRoleRefusal, refused.Message, StringComparison.Ordinal);
            Assert.True(await ScalarBooleanAsync(DatabaseConnection(database), "SELECT to_regclass('public.__ef_history_identity') IS NULL"));
        }
        finally
        {
            await DropDatabaseAsync(database);
            await DropRoleAsync(role);
        }
    }

    /// <summary>
    /// One context over the owner connection, as <c>ModuleMigrator</c> builds it, stopped at <paramref name="target"/> so the
    /// companies can be seeded between the revision that creates the role tables and the revision that grants into them.
    /// </summary>
    private async Task MigrateAsync(string database, string? target, string? username = null)
    {
        var options = new DbContextOptionsBuilder<IdentityDbContext>();
        options.UseErpPostgres(DatabaseConnection(database, username), typeof(IdentityDbContext));

        await using var context = new IdentityDbContext(options.Options);
        await context.Database.GetService<IMigrator>().MigrateAsync(target, Ct);
    }

    private async Task<Guid[]> SeedCompaniesAsync(string database, string? username = null)
    {
        var tenants = new[] { Guid.CreateVersion7(), Guid.CreateVersion7() };
        var sql = new StringBuilder();
        for (var index = 0; index < tenants.Length; index++)
        {
            // FORCE RLS checks app.tenant_id for the table's owner too, so a seeded company is published before its rows.
            sql.AppendLine(CultureInfo.InvariantCulture, $"SET app.tenant_id = '{tenants[index]}';");
            sql.AppendLine(
                CultureInfo.InvariantCulture,
                $"INSERT INTO identity.tenants (id, name, country_code, base_currency, created_at) VALUES ('{tenants[index]}', 'Pilot {index + 1}', '{Countries[index]}', '{Currencies[index]}', now());");
            foreach (var role in StarterRoles)
            {
                sql.AppendLine(
                    CultureInfo.InvariantCulture,
                    $"INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES ('{Guid.CreateVersion7()}', '{tenants[index]}', '{role}');");
            }
        }

        await ExecuteAsync(DatabaseConnection(database, username), sql.ToString());
        return tenants;
    }

    private async Task<List<GrantedPermission>> ReadPermissionsAsync(string database)
    {
        const string Sql = """
            SELECT p.tenant_id::text, r.name, p.permission
              FROM identity.tenant_role_permissions p
              JOIN identity.tenant_roles r ON r.id = p.role_id
            """;

        var rows = new List<GrantedPermission>();
        await using var connection = new NpgsqlConnection(DatabaseConnection(database));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(Sql, connection);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            rows.Add(new GrantedPermission(Guid.Parse(reader.GetString(0)), reader.GetString(1), reader.GetString(2)));
        }

        return rows;
    }

    private static string[] Permissions(List<GrantedPermission> granted, Guid tenant, string role, string prefix) =>
        [.. granted
            .Where(row => row.TenantId == tenant && row.Role == role && row.Permission.StartsWith(prefix, StringComparison.Ordinal))
            .Select(row => row.Permission)
            .Order(StringComparer.Ordinal)];

    private IConfiguration Configuration(string migrationsConnectionString) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"ConnectionStrings:{ConnectionStringNames.Runtime}"] = postgres.AppConnectionString,
                [$"ConnectionStrings:{ConnectionStringNames.Migrations}"] = migrationsConnectionString,
            })
            .Build();

    private async Task<string> CreateDatabaseAsync(string? owner = null)
    {
        var database = $"erpcore_grant_{Guid.NewGuid():N}";
        var ownerClause = owner is null ? string.Empty : $" OWNER \"{owner}\"";
        await ExecuteAsync(postgres.MigrationsConnectionString, $"CREATE DATABASE \"{database}\"{ownerClause}");
        return database;
    }

    private async Task DropDatabaseAsync(string database)
    {
        // Only the pools this class opened to the throwaway database: clearing every pool would close connections other classes
        // are using. Any pool missed here holds connections the forced drop has already ended, and is never used again.
        foreach (var connectionString in _issued.Where(issued => issued.Database == database).Select(issued => issued.ConnectionString))
        {
            NpgsqlConnection.ClearPool(new NpgsqlConnection(connectionString));
        }

        await ExecuteAsync(postgres.MigrationsConnectionString, $"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)");
    }

    /// <summary>A throwaway login that may not bypass row-level security, as a least-privilege migrations role would be.</summary>
    private async Task<string> CreateRoleAsync()
    {
        var role = $"erpcore_grant_probe_{Guid.NewGuid():N}"[..32];
        await ExecuteAsync(postgres.MigrationsConnectionString, $"""
            CREATE ROLE {role} WITH LOGIN PASSWORD '{ProbePassword}' NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE;
            """);
        return role;
    }

    private async Task DropRoleAsync(string role) =>
        await ExecuteAsync(postgres.MigrationsConnectionString, $"DROP ROLE IF EXISTS {role}");

    private readonly System.Collections.Concurrent.ConcurrentBag<(string Database, string ConnectionString)> _issued = [];

    private string DatabaseConnection(string database, string? username = null)
    {
        var builder = new NpgsqlConnectionStringBuilder(postgres.MigrationsConnectionString) { Database = database };
        if (username is not null)
        {
            builder.Username = username;
            builder.Password = ProbePassword;
        }

        _issued.Add((database, builder.ConnectionString));
        return builder.ConnectionString;
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<bool> ScalarBooleanAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(Ct) is true;
    }

    private sealed record GrantedPermission(Guid TenantId, string Role, string Permission);
}
