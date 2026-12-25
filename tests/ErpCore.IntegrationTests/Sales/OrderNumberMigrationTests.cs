using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Sales.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// <c>AddOrderNumber</c> on a database with orders (GH #823): each company's orders are numbered per order-date year in creation order,
/// by the migration role that bypasses row-level security. A role that does not bypass it sees no order, and the migration fails whole.
/// </summary>
public sealed class OrderNumberMigrationTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Before = "20261224125749_AddPriceDocumentMark";

    private const string ProbePassword = "probe";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly System.Collections.Concurrent.ConcurrentBag<(string Database, string ConnectionString)> _issued = [];

    [Fact]
    public async Task Old_orders_are_numbered_per_company_and_year_in_creation_order()
    {
        var role = await CreateRoleAsync();
        var database = await CreateDatabaseAsync(role);
        try
        {
            await MigrateAsync(database, Before, role);
            var first = Guid.CreateVersion7();
            var second = Guid.CreateVersion7();
            var large = Guid.CreateVersion7();
            await using var owner = new NpgsqlConnection(DatabaseConnection(database));
            await owner.OpenAsync(Ct);

            // Created in the order of the minute; the order dates run another way, so numbering by date would differ.
            await SeedAsync(owner, first, "c-2026-early", "2026-05-20", minute: 1);
            await SeedAsync(owner, second, "d-2026-early", "2026-06-01", minute: 2);
            await SeedAsync(owner, first, "c-2025", "2025-11-30", minute: 3);
            await SeedAsync(owner, first, "c-2026-late", "2026-01-05", minute: 4);
            await SeedAsync(owner, second, "d-2026-late", "2026-02-01", minute: 5);
            await SeedAsync(owner, first, "c-2026-last", "2026-03-01", minute: 6);

            // Past four digits the number is written as it is.
            await TestDatabase.ExecuteAsync(
                owner,
                $"""
                INSERT INTO sales.orders (id, tenant_id, customer_id, order_date, status, version, deletion_marked, created_at, updated_at)
                SELECT gen_random_uuid(), '{large}', gen_random_uuid(), DATE '2026-04-01', 'draft', 1, false,
                       TIMESTAMPTZ '2026-04-01 00:00:00+00' + n * INTERVAL '1 second', TIMESTAMPTZ '2026-04-01 00:00:00+00'
                  FROM generate_series(1, 10001) AS n
                """,
                Ct);

            await MigrateAsync(database, target: null, role);

            var numbers = await TestDatabase.StringsAsync(
                owner,
                $"SELECT comment || '|' || number FROM sales.orders WHERE tenant_id IN ('{first}', '{second}')",
                Ct);
            string[] expected =
            [
                "c-2026-early|SF/2026/0001",
                "c-2025|SF/2025/0001",
                "c-2026-late|SF/2026/0002",
                "c-2026-last|SF/2026/0003",
                "d-2026-early|SF/2026/0001",
                "d-2026-late|SF/2026/0002",
            ];
            Assert.Equal(expected.Order(StringComparer.Ordinal), numbers.Order(StringComparer.Ordinal));

            var longest = await TestDatabase.StringsAsync(
                owner,
                $"SELECT number FROM sales.orders WHERE tenant_id = '{large}' ORDER BY created_at DESC LIMIT 1",
                Ct);
            Assert.Equal(["SF/2026/10001"], longest);

            // The orders themselves are as they were.
            Assert.Equal(
                0L,
                await TestDatabase.CountAsync(
                    owner,
                    $"SELECT count(*) FROM sales.orders WHERE tenant_id <> '{large}' AND (version <> 1 OR updated_at <> TIMESTAMPTZ '2026-07-01 00:00:00+00')",
                    Ct));
        }
        finally
        {
            await DropDatabaseAsync(database);
            await DropRoleAsync(role);
        }
    }

    [Fact]
    public async Task A_role_under_row_security_fails_the_migration_instead_of_leaving_orders_unnumbered()
    {
        var role = await CreateRoleAsync();
        var database = await CreateDatabaseAsync(role);
        try
        {
            await MigrateAsync(database, Before, role);
            await using var owner = new NpgsqlConnection(DatabaseConnection(database));
            await owner.OpenAsync(Ct);
            await SeedAsync(owner, Guid.CreateVersion7(), "first", "2026-05-20", minute: 1);
            await ExecuteAsync(postgres.MigrationsConnectionString, $"ALTER ROLE {role} NOBYPASSRLS");

            var refused = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(database, target: null, role));

            Assert.Equal(PostgresErrorCodes.NotNullViolation, refused.SqlState);
            Assert.Equal(
                0L,
                await TestDatabase.CountAsync(
                    owner,
                    "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'sales' AND table_name = 'orders' AND column_name = 'number'",
                    Ct));
        }
        finally
        {
            await DropDatabaseAsync(database);
            await DropRoleAsync(role);
        }
    }

    private static Task<int> SeedAsync(NpgsqlConnection owner, Guid tenant, string comment, string orderDate, int minute) =>
        TestDatabase.ExecuteAsync(
            owner,
            $"""
            INSERT INTO sales.orders (id, tenant_id, customer_id, order_date, status, comment, version, deletion_marked, created_at, updated_at)
            VALUES ('{Guid.CreateVersion7()}', '{tenant}', '{Guid.CreateVersion7()}', DATE '{orderDate}', 'draft', '{comment}', 1, false,
                    TIMESTAMPTZ '2026-07-01 00:00:00+00' + INTERVAL '{minute} minutes', TIMESTAMPTZ '2026-07-01 00:00:00+00')
            """,
            Ct);

    private async Task MigrateAsync(string database, string? target, string username)
    {
        var options = new DbContextOptionsBuilder<SalesDbContext>();
        options.UseErpPostgres(DatabaseConnection(database, username), typeof(SalesDbContext));

        await using var context = new SalesDbContext(options.Options);
        await context.Database.GetService<IMigrator>().MigrateAsync(target, Ct);
    }

    private async Task<string> CreateDatabaseAsync(string owner)
    {
        var database = $"erpcore_ordernum_{Guid.NewGuid():N}";
        await ExecuteAsync(postgres.MigrationsConnectionString, $"CREATE DATABASE \"{database}\" OWNER \"{owner}\"");
        return database;
    }

    private async Task DropDatabaseAsync(string database)
    {
        foreach (var connectionString in _issued.Where(issued => issued.Database == database).Select(issued => issued.ConnectionString))
        {
            NpgsqlConnection.ClearPool(new NpgsqlConnection(connectionString));
        }

        await ExecuteAsync(postgres.MigrationsConnectionString, $"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)");
    }

    /// <summary>The production shape of the migrations role: the owner, bypassing row-level security, but not a superuser.</summary>
    private async Task<string> CreateRoleAsync()
    {
        var role = $"erpcore_ordernum_owner_{Guid.NewGuid():N}"[..32];
        await ExecuteAsync(postgres.MigrationsConnectionString, $"""
            CREATE ROLE {role} WITH LOGIN PASSWORD '{ProbePassword}' NOSUPERUSER BYPASSRLS NOCREATEDB NOCREATEROLE;
            GRANT erpcore_idempotency_sweeper TO {role} WITH SET TRUE, INHERIT FALSE;
            """);
        return role;
    }

    private async Task DropRoleAsync(string role) =>
        await ExecuteAsync(postgres.MigrationsConnectionString, $"DROP ROLE IF EXISTS {role}");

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
