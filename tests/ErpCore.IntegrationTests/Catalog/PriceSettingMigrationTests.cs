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

    private const string BeforeCardPrices = "20261224181157_AddProductCharacteristics";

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

    [Fact]
    public async Task The_card_prices_there_are_become_history_without_a_time_and_a_new_one_stops_the_rollback()
    {
        var role = await CreateRoleAsync();
        var database = await CreateDatabaseAsync(role);
        try
        {
            await MigrateAsync(database, BeforeCardPrices, role);
            var (tenant, list, product, line) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
            var (posted, unposted, unpostedLine) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
            await SqlAsync(
                database,
                Document(posted, "posted", "2026-03-01"),
                Document(unposted, "unposted", "2026-04-01"),
                $"INSERT INTO catalog.price_setting_lines (id, tenant_id, document_id, product_id, row_no) VALUES ('{line}', '{tenant}', '{posted}', '{product}', 1), ('{unpostedLine}', '{tenant}', '{unposted}', '{product}', 1)",
                // The posted document stands on a card price of 4 and, in another list, on a price of another document; the unposted one put its price back.
                Cell(line, list, "4", "NULL"),
                Cell(line, Guid.CreateVersion7(), "5", $"'{unposted}'"),
                Cell(unpostedLine, list, "6", "NULL"),
                Item("7", "2026-02-01", "NULL"),
                Item("8", "2026-03-01", $"'{posted}'"));

            // The copy names a price list and a product that this throwaway company does not have.
            await ExecuteAsync(postgres.MigrationsConnectionString, $"ALTER ROLE {role} SET session_replication_role = replica");
            NpgsqlConnection.ClearPool(new NpgsqlConnection(DatabaseConnection(database, role)));
            await MigrateAsync(database, target: null, role);

            await using var owner = new NpgsqlConnection(DatabaseConnection(database));
            await owner.OpenAsync(Ct);
            await using (var read = new NpgsqlCommand("SELECT string_agg(valid_from || ' ' || unit_price::numeric(18,0) || ' ' || (set_at IS NULL AND set_by IS NULL), ', ' ORDER BY valid_from) FROM catalog.product_card_prices", owner))
            {
                Assert.Equal("2026-02-01 7 true, 2026-03-01 4 true", await read.ExecuteScalarAsync(Ct));
            }

            // Only copied rows: the rollback loses nothing. After a price of today's program it is refused.
            await MigrateAsync(database, BeforeCardPrices, role);
            await MigrateAsync(database, target: null, role);
            await SqlAsync(database, $"INSERT INTO catalog.product_card_prices (id, tenant_id, price_list_id, product_id, valid_from, unit_price, set_at) VALUES (gen_random_uuid(), '{tenant}', '{list}', '{product}', '2026-05-01', 9, now())");
            var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(database, BeforeCardPrices, role));
            Assert.Contains("catalog.product_card_prices_rollback_refused", refused.MessageText, StringComparison.Ordinal);
            Assert.Equal(3L, await TestDatabase.CountAsync(owner, "SELECT count(*) FROM catalog.product_card_prices", Ct));

            string Document(Guid id, string status, string date) =>
                $"INSERT INTO catalog.price_setting_documents (id, tenant_id, status, number, document_date, comment, zero_prices_off, created_at, posted_at, updated_at, version) VALUES ('{id}', '{tenant}', '{status}', '{id}'::text::varchar(20), '{date}', '', true, now(), now(), now(), 1)";

            string Cell(Guid owningLine, Guid priceList, string previous, string source) =>
                $"INSERT INTO catalog.price_setting_cells (id, tenant_id, line_id, price_list_id, new_unit_price, had_previous_row, previous_unit_price, previous_source_document_id) VALUES (gen_random_uuid(), '{tenant}', '{owningLine}', '{priceList}', 8, true, {previous}, {source})";

            string Item(string price, string date, string source) =>
                $"INSERT INTO catalog.price_list_items (id, tenant_id, price_list_id, product_id, unit_price, valid_from, source_document_id) VALUES (gen_random_uuid(), '{tenant}', '{list}', '{product}', {price}, '{date}', {source})";
        }
        finally
        {
            await DropDatabaseAsync(database);
            await DropRoleAsync(role);
        }
    }

    /// <summary>Rows written by the superuser with foreign keys and guards off.</summary>
    private async Task SqlAsync(string database, params string[] statements)
    {
        await using var connection = new NpgsqlConnection(DatabaseConnection(database));
        await connection.OpenAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(connection, "SET LOCAL session_replication_role = replica", Ct);
        foreach (var statement in statements)
        {
            await TestDatabase.ExecuteAsync(connection, statement, Ct);
        }

        await transaction.CommitAsync(Ct);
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
