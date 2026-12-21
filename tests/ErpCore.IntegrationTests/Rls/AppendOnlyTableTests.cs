using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Rls;

/// <summary>
/// An append-only table (the Ledger journal) is held by two things: <see cref="RlsSql.GrantApp"/> keeps the runtime role to
/// <c>SELECT, INSERT</c>, and <see cref="RlsSql.PreventMutation"/> refuses UPDATE, DELETE and TRUNCATE for everyone else,
/// the table owner included. Each test builds a throwaway table in a schema of its own.
/// </summary>
public sealed class AppendOnlyTableTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Table = "journal";

    private static readonly string[] AllPrivileges = ["SELECT", "INSERT", "UPDATE", "DELETE", "TRUNCATE", "REFERENCES", "TRIGGER"];

    private readonly string _schema = $"probe_{Guid.NewGuid():N}";

    private string Qualified => $"\"{_schema}\".\"{Table}\"";

    public async ValueTask InitializeAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, cancellationToken);
        await TestDatabase.ExecuteAsync(
            owner,
            $"""
            CREATE SCHEMA "{_schema}";
            CREATE TABLE {Qualified} (id uuid PRIMARY KEY, tenant_id uuid NOT NULL, note text NOT NULL);
            """,
            cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, CancellationToken.None);
        await TestDatabase.ExecuteAsync(owner, $"""DROP SCHEMA "{_schema}" CASCADE""", CancellationToken.None);
    }

    [Theory]
    [InlineData(TablePrivileges.AppendOnly, new[] { "INSERT", "SELECT" })]
    [InlineData(TablePrivileges.NoDelete, new[] { "INSERT", "SELECT", "UPDATE" })]
    [InlineData(TablePrivileges.ReadWrite, new[] { "DELETE", "INSERT", "SELECT", "UPDATE" })]
    public async Task Each_privilege_set_gives_the_app_role_exactly_its_privileges(TablePrivileges privileges, string[] expected)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await ApplyAsync(privileges, preventMutation: false, cancellationToken);

        Assert.Equal(expected, await AppRolePrivilegesAsync(cancellationToken));
    }

    [Fact]
    public async Task The_app_role_can_append_and_read_but_not_update_delete_or_truncate()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await ApplyAsync(TablePrivileges.AppendOnly, preventMutation: true, cancellationToken);
        var tenant = TenantId.New();
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant, cancellationToken);

        await InsertAsync(app, tenant, "first", cancellationToken);
        Assert.Equal(["first"], await NotesAsync(app, cancellationToken));

        foreach (var statement in new[] { $"UPDATE {Qualified} SET note = 'changed'", $"DELETE FROM {Qualified}", $"TRUNCATE {Qualified}" })
        {
            var failure = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(app, statement, cancellationToken));

            // The missing grant stops the runtime role before the trigger or the row-level policy are ever reached.
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, failure.SqlState);
            Assert.Contains("permission denied for table", failure.MessageText, StringComparison.Ordinal);
        }

        Assert.Equal(["first"], await NotesAsync(app, cancellationToken));
    }

    [Fact]
    public async Task PreventMutation_refuses_update_delete_and_truncate_even_for_the_table_owner()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        // Full grants on purpose: only the trigger can stand in the way here.
        await ApplyAsync(TablePrivileges.ReadWrite, preventMutation: true, cancellationToken);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, cancellationToken);

        // A statement trigger refuses before any row is looked at, so an empty table is protected as well.
        await AssertRefusedAsync(owner, $"DELETE FROM {Qualified} WHERE false", "DELETE", cancellationToken);

        await InsertAsync(owner, TenantId.New(), "first", cancellationToken);
        await AssertRefusedAsync(owner, $"UPDATE {Qualified} SET note = 'changed'", "UPDATE", cancellationToken);
        await AssertRefusedAsync(owner, $"DELETE FROM {Qualified}", "DELETE", cancellationToken);
        await AssertRefusedAsync(owner, $"TRUNCATE {Qualified}", "TRUNCATE", cancellationToken);
        Assert.Equal(["first"], await NotesAsync(owner, cancellationToken));

        // Appending stays possible.
        await InsertAsync(owner, TenantId.New(), "second", cancellationToken);
        Assert.Equal(["first", "second"], await NotesAsync(owner, cancellationToken));
    }

    [Fact]
    public async Task A_grant_alone_does_not_bind_the_table_owner()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await ApplyAsync(TablePrivileges.AppendOnly, preventMutation: false, cancellationToken);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, cancellationToken);
        await InsertAsync(owner, TenantId.New(), "first", cancellationToken);

        // The owner needs no grant, so only PreventMutation can make a journal immutable for it.
        Assert.Equal(1, await TestDatabase.ExecuteAsync(owner, $"UPDATE {Qualified} SET note = 'changed'", cancellationToken));
    }

    private async Task ApplyAsync(TablePrivileges privileges, bool preventMutation, CancellationToken cancellationToken)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, cancellationToken);
        await TestDatabase.ExecuteAsync(owner, RlsSql.EnableFor(_schema, Table), cancellationToken);
        await TestDatabase.ExecuteAsync(owner, RlsSql.GrantApp(_schema, Table, privileges), cancellationToken);
        if (preventMutation)
        {
            await TestDatabase.ExecuteAsync(owner, RlsSql.PreventMutation(_schema, Table), cancellationToken);
        }
    }

    private async Task<string[]> AppRolePrivilegesAsync(CancellationToken cancellationToken)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT p FROM unnest(@all) AS p WHERE has_table_privilege(@role::name, format('%I.%I', @schema, @table), p) ORDER BY p",
            owner);
        command.Parameters.AddWithValue("all", AllPrivileges);
        command.Parameters.AddWithValue("role", PostgresFixture.AppRole);
        command.Parameters.AddWithValue("schema", _schema);
        command.Parameters.AddWithValue("table", Table);
        return await ReadStringsAsync(command, cancellationToken);
    }

    private async Task InsertAsync(NpgsqlConnection connection, TenantId tenant, string note, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand($"INSERT INTO {Qualified} (id, tenant_id, note) VALUES (@id, @tenant, @note)", connection);
        command.Parameters.AddWithValue("id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("tenant", tenant.Value);
        command.Parameters.AddWithValue("note", note);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<string[]> NotesAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand($"SELECT note FROM {Qualified} ORDER BY note", connection);
        return await ReadStringsAsync(command, cancellationToken);
    }

    private async Task AssertRefusedAsync(NpgsqlConnection connection, string sql, string operation, CancellationToken cancellationToken)
    {
        var failure = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(connection, sql, cancellationToken));

        Assert.Equal(PostgresErrorCodes.RestrictViolation, failure.SqlState);
        Assert.Contains($"{_schema}.{Table} is append-only: {operation} is not allowed", failure.MessageText, StringComparison.Ordinal);
    }

    private static async Task<string[]> ReadStringsAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        var values = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            values.Add(reader.GetString(0));
        }

        return [.. values];
    }
}
