using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Ledger;

/// <summary>
/// The journal is append-only: the runtime role may only read and append, and the trigger refuses UPDATE, DELETE and TRUNCATE for every
/// role, the table owner included. Both are proved against the migrated tables, not a throwaway one. An entry and its lines are written
/// together, so the row this inserts satisfies the schema without inventing a posting.
/// </summary>
public sealed class JournalAppendOnlyTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_runtime_role_may_append_and_read_but_not_update_or_delete()
    {
        var tenant = TenantId.New();
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant, Ct);
        var entry = await InsertAsync(app, tenant);

        foreach (var statement in new[]
                 {
                     "UPDATE ledger.journal_entries SET description = 'changed'",
                     "DELETE FROM ledger.journal_lines",
                     "DELETE FROM ledger.journal_entries",
                 })
        {
            var failure = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(app, statement, Ct));

            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, failure.SqlState);
            Assert.Contains("permission denied for table", failure.MessageText, StringComparison.Ordinal);
        }

        Assert.Equal(
            1,
            await TestDatabase.CountAsync(
                app,
                $"SELECT count(*) FROM ledger.journal_entries WHERE id = '{entry}'",
                Ct));
    }

    [Fact]
    public async Task PreventMutation_refuses_update_and_delete_even_for_the_owner()
    {
        var tenant = TenantId.New();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await InsertAsync(owner, tenant);

        foreach (var (statement, operation, table) in new[]
                 {
                     ("UPDATE ledger.journal_entries SET description = 'changed'", "UPDATE", "journal_entries"),
                     ("DELETE FROM ledger.journal_entries", "DELETE", "journal_entries"),
                     ("TRUNCATE ledger.journal_lines", "TRUNCATE", "journal_lines"),
                 })
        {
            var failure = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(owner, statement, Ct));

            Assert.Equal(PostgresErrorCodes.RestrictViolation, failure.SqlState);
            Assert.Contains(
                $"ledger.{table} is append-only: {operation} is not allowed",
                failure.MessageText,
                StringComparison.Ordinal);
        }
    }

    /// <summary>One balanced entry with one line, written as the connection's role.</summary>
    private static async Task<Guid> InsertAsync(NpgsqlConnection connection, TenantId tenant)
    {
        var entry = Guid.CreateVersion7();
        await TestDatabase.ExecuteAsync(
            connection,
            $"""
            INSERT INTO ledger.journal_entries (id, tenant_id, date, description, source_type, source_event_id, posted_at)
            VALUES ('{entry}', '{tenant.Value}', '2026-11-28', 'append-only test', 'test.entry', '{Guid.CreateVersion7()}', now());
            INSERT INTO ledger.journal_lines (id, tenant_id, entry_id, line_no, account_code, debit, credit, currency)
            VALUES ('{Guid.CreateVersion7()}', '{tenant.Value}', '{entry}', 1, '200', 10.00, 0.00, 'PLN');
            """,
            Ct);
        return entry;
    }
}
