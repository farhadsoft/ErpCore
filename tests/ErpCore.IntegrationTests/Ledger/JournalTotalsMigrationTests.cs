using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Ledger.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace ErpCore.IntegrationTests.Ledger;

/// <summary>
/// <c>AddJournalTotals</c> on a journal that is already there, down and up again, as the role that owns the tables and bypasses row-level
/// security, as in production. The migration holds its own copy of the fill, so the rebuild has to come to the same rows.
/// </summary>
public sealed class JournalTotalsMigrationTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Before = "20261223191706_AddAccountNameSettled";

    private const string Totals = "20261227082237_AddJournalTotals";

    private const string First = "0199f000-0000-7000-8000-000000000001";

    private const string Second = "0199f000-0000-7000-8000-000000000002";

    private const string RolePassword = "probe";

    private readonly string _database = $"erpcore_totals_{Guid.NewGuid():N}";

    private readonly string _role = $"erpcore_totals_owner_{Guid.NewGuid():N}"[..36];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, $"CREATE ROLE {_role} WITH LOGIN PASSWORD '{RolePassword}' NOSUPERUSER BYPASSRLS NOCREATEDB NOCREATEROLE", Ct);
        await TestDatabase.ExecuteAsync(owner, $"CREATE DATABASE {_database} OWNER {_role}", Ct);
    }

    public async ValueTask DisposeAsync()
    {
        NpgsqlConnection.ClearPool(new NpgsqlConnection(ConnectionString()));
        NpgsqlConnection.ClearPool(new NpgsqlConnection(ConnectionString(asRole: true)));
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, CancellationToken.None);
        await TestDatabase.ExecuteAsync(owner, $"DROP DATABASE IF EXISTS {_database} WITH (FORCE)", CancellationToken.None);
        await TestDatabase.ExecuteAsync(owner, $"DROP ROLE IF EXISTS {_role}", CancellationToken.None);
    }

    [Fact]
    public async Task A_journal_from_before_is_filled_in_and_again_after_a_step_back()
    {
        await MigrateAsync(Before);
        await ExecuteAsync($"INSERT INTO ledger.account_roles (id, tenant_id, role, account_code) VALUES (gen_random_uuid(), '{First}', 'inventory.goods', '330')");
        await EntryAsync(First, "2026-11-28", "sales.invoice", "0199f000-0000-7000-8000-000000000011", "200", "330", 10.50m);
        await EntryAsync(First, "2026-11-28", "sales.invoice", "0199f000-0000-7000-8000-000000000012", "200", "700", 4.25m);
        await EntryAsync(First, "2026-11-28", "sales.invoice", "0199f000-0000-7000-bfff-ffffffffffff", "200", "700", 1.00m);
        await EntryAsync(Second, "2026-11-28", "sales.invoice", "0199f000-0000-7000-8000-000000000014", "200", "330", 7.00m);

        await MigrateAsync(Totals);
        string[] accounts =
        [
            $"{First} 2026-11-28 200 15.75 0.00 3",
            $"{First} 2026-11-28 330 0.00 10.50 1",
            $"{First} 2026-11-28 700 0.00 5.25 2",
            $"{Second} 2026-11-28 200 7.00 0.00 1",
            $"{Second} 2026-11-28 330 0.00 7.00 1",
        ];

        // 0x8000000000000012 + 0xbfffffffffffffff and so on, as signed 64-bit numbers. The second company has no stock role.
        const long lowest = long.MinValue;
        string[] sources =
        [
            $"{First} 2026-11-28 sales.invoice false 2 {(decimal)(lowest + 0x12) + unchecked((long)0xbfffffffffffffff)}",
            $"{First} 2026-11-28 sales.invoice true 1 {lowest + 0x11}",
            $"{Second} 2026-11-28 sales.invoice false 1 {lowest + 0x14}",
        ];
        Assert.Equal(accounts, await AccountDaysAsync());
        Assert.Equal(sources, await SourceDaysAsync());

        // Back, an entry of the older version, and forward again.
        await MigrateAsync(Before);
        await EntryAsync(Second, "2026-11-30", "sales.invoice", "0199f000-0000-7000-8000-000000000015", "200", "700", 2.00m);
        await MigrateAsync(Totals);
        accounts = [.. accounts, $"{Second} 2026-11-30 200 2.00 0.00 1", $"{Second} 2026-11-30 700 0.00 2.00 1"];
        sources = [.. sources, $"{Second} 2026-11-30 sales.invoice false 1 {lowest + 0x15}"];
        Assert.Equal(accounts, await AccountDaysAsync());
        Assert.Equal(sources, await SourceDaysAsync());

        await new RebuildJournalTotals(NullLogger<RebuildJournalTotals>.Instance).RunAsync(ConnectionString(asRole: true), Ct);
        Assert.Equal(accounts, await AccountDaysAsync());
        Assert.Equal(sources, await SourceDaysAsync());
    }

    private Task EntryAsync(string tenant, string date, string sourceType, string sourceId, string debit, string credit, decimal amount) =>
        ExecuteAsync(FormattableString.Invariant(
            $"""
             WITH entry AS (
               INSERT INTO ledger.journal_entries (id, tenant_id, date, description, source_type, source_event_id, posted_at)
               VALUES (gen_random_uuid(), '{tenant}', '{date}', 'Old', '{sourceType}', '{sourceId}', now()) RETURNING id)
             INSERT INTO ledger.journal_lines (id, tenant_id, entry_id, line_no, account_code, debit, credit, currency)
             SELECT gen_random_uuid(), '{tenant}', entry.id, line.no, line.account, line.debit, line.credit, 'PLN'
             FROM entry, (VALUES (1, '{debit}', {amount}, 0), (2, '{credit}', 0, {amount})) AS line (no, account, debit, credit)
             """));

    private Task<List<string>> AccountDaysAsync() =>
        StringsAsync("SELECT concat_ws(' ', tenant_id, date, account_code, debit, credit, lines) FROM ledger.account_days ORDER BY tenant_id, date, account_code");

    private Task<List<string>> SourceDaysAsync() =>
        StringsAsync("""
            SELECT concat_ws(' ', tenant_id, date, source_type, has_stock_line::text, entries, fingerprint)
            FROM ledger.source_days ORDER BY tenant_id, date, source_type, has_stock_line
            """);

    private async Task<List<string>> StringsAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(ConnectionString(), Ct);
        return await TestDatabase.StringsAsync(owner, sql, Ct);
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(ConnectionString(), Ct);
        await TestDatabase.ExecuteAsync(owner, sql, Ct);
    }

    private async Task MigrateAsync(string target)
    {
        var options = new DbContextOptionsBuilder<LedgerDbContext>();
        options.UseErpPostgres(ConnectionString(asRole: true), typeof(LedgerDbContext));
        await using var context = new LedgerDbContext(options.Options);
        await context.Database.GetService<IMigrator>().MigrateAsync(target, Ct);
    }

    private string ConnectionString(bool asRole = false)
    {
        var builder = new NpgsqlConnectionStringBuilder(postgres.MigrationsConnectionString) { Database = _database };
        if (asRole)
        {
            builder.Username = _role;
            builder.Password = RolePassword;
        }

        return builder.ConnectionString;
    }
}
