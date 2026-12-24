using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Catalog.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>
/// <c>AddPriceSetting</c> Down refuses once a numbered price document exists, since rolling back would erase the numbered history and
/// the source of every price a document set; with only drafts it rolls back and removes the tables (GH #775, plan M35).
/// </summary>
public sealed class PriceSettingMigrationTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Before = "20261223083540_AddStandardPriceKind";

    private const string ProbePassword = "probe";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Down_refuses_while_a_numbered_document_exists_and_keeps_the_tables()
    {
        var role = await CreateRoleAsync();
        var database = await CreateDatabaseAsync(role);
        try
        {
            await MigrateAsync(database, target: null, role);
            await SeedAsync(database, status: "posted", number: "'T-1'");

            var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(database, Before, role));

            Assert.Contains("catalog.price_setting_rollback_refused", refused.MessageText, StringComparison.Ordinal);
            await using var owner = new NpgsqlConnection(DatabaseConnection(database));
            await owner.OpenAsync(Ct);
            Assert.Equal(1L, await TestDatabase.CountAsync(owner, "SELECT count(*) FROM catalog.price_setting_documents", Ct));
        }
        finally
        {
            await DropDatabaseAsync(database);
            await DropRoleAsync(role);
        }
    }

    [Fact]
    public async Task Down_with_only_drafts_removes_the_price_setting_tables()
    {
        var role = await CreateRoleAsync();
        var database = await CreateDatabaseAsync(role);
        try
        {
            await MigrateAsync(database, target: null, role);
            await SeedAsync(database, status: "draft", number: "NULL");

            await MigrateAsync(database, Before, role);

            await using var owner = new NpgsqlConnection(DatabaseConnection(database));
            await owner.OpenAsync(Ct);
            Assert.Equal(
                0L,
                await TestDatabase.CountAsync(owner, "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'catalog' AND table_name LIKE 'price_setting%'", Ct));
        }
        finally
        {
            await DropDatabaseAsync(database);
            await DropRoleAsync(role);
        }
    }

    private async Task MigrateAsync(string database, string? target, string username)
    {
        var options = new DbContextOptionsBuilder<CatalogDbContext>();
        options.UseErpPostgres(DatabaseConnection(database, username), typeof(CatalogDbContext));

        await using var context = new CatalogDbContext(options.Options);
        await context.Database.GetService<IMigrator>().MigrateAsync(target, Ct);
    }

    /// <summary>One document through the superuser with foreign keys and the guards switched off: the company need not exist.</summary>
    private async Task SeedAsync(string database, string status, string number)
    {
        await using var connection = new NpgsqlConnection(DatabaseConnection(database));
        await connection.OpenAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(connection, "SET LOCAL session_replication_role = replica", Ct);
        await TestDatabase.ExecuteAsync(
            connection,
            $"INSERT INTO catalog.price_setting_documents (id, tenant_id, status, number, document_date, comment, zero_prices_off, created_at, posted_at, updated_at, version) VALUES ('{Guid.CreateVersion7()}', '{Guid.CreateVersion7()}', '{status}', {number}, current_date, '', true, now(), {(status == "posted" ? "now()" : "NULL")}, now(), 1)",
            Ct);
        await transaction.CommitAsync(Ct);
    }

    private async Task<string> CreateDatabaseAsync(string owner)
    {
        var database = $"erpcore_price_{Guid.NewGuid():N}";
        await ExecuteAsync(postgres.MigrationsConnectionString, $"CREATE DATABASE \"{database}\" OWNER \"{owner}\"");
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

    /// <summary>The production shape of the migrations role: the owner, bypassing row-level security, but not a superuser.</summary>
    private async Task<string> CreateRoleAsync()
    {
        var role = $"erpcore_price_owner_{Guid.NewGuid():N}"[..32];
        await ExecuteAsync(postgres.MigrationsConnectionString, $"""
            CREATE ROLE {role} WITH LOGIN PASSWORD '{ProbePassword}' NOSUPERUSER BYPASSRLS NOCREATEDB NOCREATEROLE;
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
}
