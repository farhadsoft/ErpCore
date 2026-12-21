using ErpCore.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(ErpCore.IntegrationTests.PostgresServer))]

namespace ErpCore.IntegrationTests;

/// <summary>
/// The one PostgreSQL 17 server of a test run and its migrated template database. It starts a Testcontainers container,
/// or uses the server named by ERPCORE_TEST_PG (a superuser connection string) when one is given, as each CI shard does with its
/// own service container. The template is migrated once, through connections that are never pooled, and then closed to
/// connections: <c>CREATE DATABASE ... TEMPLATE</c> refuses a template that has a session open, and nothing may write to it after
/// migration. Each test class copies it through <see cref="PostgresFixture"/>.
/// </summary>
public sealed class PostgresServer : IAsyncLifetime
{
    private const string ExternalServerVariable = "ERPCORE_TEST_PG";

    private PostgreSqlContainer? _container;

    /// <summary>Superuser connection to the server's maintenance database.</summary>
    internal string AdminConnectionString { get; private set; } = string.Empty;

    /// <summary>
    /// Named per run, so test processes sharing one server (test.sh runs its shards side by side) never copy or drop each other's.
    /// </summary>
    internal string TemplateName { get; } = $"erpcore_template_{Guid.NewGuid():N}";

    public async ValueTask InitializeAsync()
    {
        var external = Environment.GetEnvironmentVariable(ExternalServerVariable);
        if (string.IsNullOrWhiteSpace(external))
        {
            // The durability flags are Testcontainers' defaults, repeated so the list matches CI's service container; 300
            // connections leave room for the test classes that run side by side.
            _container = new PostgreSqlBuilder("postgres:17-alpine")
                .WithCommand("-c", "fsync=off", "-c", "full_page_writes=off", "-c", "synchronous_commit=off", "-c", "max_connections=300")
                .Build();
            await _container.StartAsync();
            AdminConnectionString = _container.GetConnectionString();
        }
        else
        {
            AdminConnectionString = external;
        }

        // The role is cluster-wide, so an external server may already have it from an earlier run. Test processes sharing one server
        // (test.sh runs its shards side by side) take turns through a lock in the maintenance database: without it, two of them fail
        // with unique_violation on CREATE ROLE or "tuple concurrently updated" on ALTER ROLE.
        await ExecuteAsync(AdminConnectionString, $"""
            DO $$ BEGIN
              PERFORM pg_advisory_xact_lock(hashtext('erpcore-test-app-role'));
              BEGIN
                CREATE ROLE {PostgresFixture.AppRole} WITH LOGIN PASSWORD '{PostgresFixture.AppPassword}' NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE;
              EXCEPTION WHEN duplicate_object THEN
                ALTER ROLE {PostgresFixture.AppRole} WITH LOGIN PASSWORD '{PostgresFixture.AppPassword}' NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE;
              END;
            END $$;
            """);
        await ExecuteAsync(AdminConnectionString, $"""CREATE DATABASE "{TemplateName}" """);

        var migrations = Unpooled(AdminConnectionString, TemplateName, null, null);
        var runtime = Unpooled(AdminConnectionString, TemplateName, PostgresFixture.AppRole, PostgresFixture.AppPassword);
        await ExecuteAsync(migrations, $"CREATE SCHEMA wolverine AUTHORIZATION {PostgresFixture.AppRole}");

        var configuration = PostgresFixture.CreateConfiguration(runtime, migrations, null);
        var services = new ServiceCollection();
        foreach (var module in PostgresFixture.CreateModules())
        {
            module.Register(services, configuration);
        }

        await using (var provider = services.BuildServiceProvider())
        {
            await DatabaseMigrator.MigrateAllAsync(provider, configuration);
        }

        await ExecuteAsync(AdminConnectionString, $"""ALTER DATABASE "{TemplateName}" WITH ALLOW_CONNECTIONS false""");
    }

    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
        else if (AdminConnectionString.Length > 0)
        {
            await ExecuteAsync(AdminConnectionString, $"""DROP DATABASE IF EXISTS "{TemplateName}" WITH (FORCE)""");
        }
    }

    internal static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static string Unpooled(string admin, string database, string? username, string? password)
    {
        var builder = new NpgsqlConnectionStringBuilder(admin) { Database = database, Pooling = false };
        if (username is not null)
        {
            builder.Username = username;
            builder.Password = password;
        }

        return builder.ConnectionString;
    }
}
