using System.Text.Json;
using ErpCore.SharedKernel;
using Npgsql;
using NpgsqlTypes;

namespace ErpCore.IntegrationTests.Audit;

/// <summary>
/// Network data retention: security events carry the client address and the user agent raw under the fixed fields
/// <c>ip</c> and <c>userAgent</c> (personal data). <c>audit.erase_network_before</c>, owned by the NOLOGIN role
/// <c>erpcore_audit_maintainer</c> like the other maintenance functions, blanks exactly those values to <c>[erased]</c> after the cutoff:
/// the row, its actor, its company and every other field stay. The runtime role cannot call it; the maintenance ledger and
/// companies on legal hold are skipped. Each test owns its companies and its time window, so a run never touches another
/// test's rows.
/// </summary>
public sealed class AuditNetworkRetentionTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Maintainer = "erpcore_audit_maintainer";
    private const string Reason = "network retention 2026-12";
    private const string Erased = "[erased]";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Old_network_values_are_erased_in_both_tables_and_the_rest_of_the_row_stays()
    {
        await using var owner = await OwnerAsync();
        var tenant = Guid.CreateVersion7();
        var old = await SeedEntryAsync(owner, tenant, "identity.session", Changes(
            ("ip", "198.51.100.1", "203.0.113.7"),
            ("userAgent", null, "Mozilla/5.0 (probe)"),
            ("reason", null, "bad_password"),
            ("attempts", null, "3")), At(1961, 1));
        var oldGlobal = await SeedGlobalAsync(owner, "identity.session", Changes(
            ("ip", null, "203.0.113.9"),
            ("userAgent", null, "curl/8.0"),
            ("reason", null, "unknown_email")), At(1961, 1), entityTenant: null);
        var fresh = await SeedEntryAsync(owner, tenant, "identity.session", Changes(("ip", null, "203.0.113.7")), At(1961, 6));
        var freshGlobal = await SeedGlobalAsync(owner, "identity.session", Changes(("ip", null, "203.0.113.9")), At(1961, 6), entityTenant: null);
        var lookalike = await SeedEntryAsync(owner, tenant, "Party", Changes(("ipAddress", null, "203.0.113.7")), At(1961, 1));
        var otherFields = await SeedEntryAsync(owner, tenant, "Party", Changes(("Name", null, "kept")), At(1961, 1));
        var oldBefore = await RowWithoutChangesAsync(owner, "audit.entries", old);
        var globalBefore = await RowWithoutChangesAsync(owner, "audit.global_entries", oldGlobal);
        var freshBefore = await RowAsync(owner, "audit.entries", fresh);
        var freshGlobalBefore = await RowAsync(owner, "audit.global_entries", freshGlobal);
        var lookalikeBefore = await RowAsync(owner, "audit.entries", lookalike);
        var otherBefore = await RowAsync(owner, "audit.entries", otherFields);

        var result = await EraseNetworkAsync(owner, At(1961, 3));

        Assert.True(result["entries"].Matched >= 1);
        Assert.True(result["global_entries"].Matched >= 1);
        await AssertChangesAsync(owner, "audit.entries", old, Changes(
            ("ip", Erased, Erased), ("userAgent", null, Erased), ("reason", null, "bad_password"), ("attempts", null, "3")));
        await AssertChangesAsync(owner, "audit.global_entries", oldGlobal, Changes(
            ("ip", null, Erased), ("userAgent", null, Erased), ("reason", null, "unknown_email")));
        Assert.Equal(oldBefore, await RowWithoutChangesAsync(owner, "audit.entries", old));
        Assert.Equal(globalBefore, await RowWithoutChangesAsync(owner, "audit.global_entries", oldGlobal));
        Assert.Equal(freshBefore, await RowAsync(owner, "audit.entries", fresh));
        Assert.Equal(freshGlobalBefore, await RowAsync(owner, "audit.global_entries", freshGlobal));
        Assert.Equal(lookalikeBefore, await RowAsync(owner, "audit.entries", lookalike));
        Assert.Equal(otherBefore, await RowAsync(owner, "audit.entries", otherFields));
    }

    [Fact]
    public async Task A_dry_run_counts_due_rows_and_changes_nothing_and_a_bad_request_is_refused()
    {
        await using var owner = await OwnerAsync();
        var tenant = Guid.CreateVersion7();
        var entry = await SeedEntryAsync(owner, tenant, "identity.session", Changes(("ip", null, "203.0.113.7")), At(1962, 1));
        await SeedGlobalAsync(owner, "identity.session", Changes(("userAgent", null, "probe/1.0")), At(1962, 1), tenant);
        var before = await RowAsync(owner, "audit.entries", entry);

        var result = await EraseNetworkAsync(owner, At(1962, 3), dryRun: true, tenant: tenant);

        Assert.Equal((1L, 0L), result["entries"]);
        Assert.Equal((1L, 0L), result["global_entries"]);
        Assert.Equal(before, await RowAsync(owner, "audit.entries", entry));
        Assert.Equal(0, await TestDatabase.CountAsync(
            owner, $"SELECT count(*) FROM audit.global_entries WHERE entity_type = 'AuditRetention' AND entity_tenant_id = '{tenant}'", Ct));

        await AssertRefusedAsync(() => EraseNetworkAsync(owner, DateTimeOffset.UtcNow.AddDays(1)));
        await AssertRefusedAsync(() => EraseNetworkAsync(owner, At(1962, 3), batch: 0));
        await AssertRefusedAsync(() => EraseNetworkAsync(owner, At(1962, 3), reason: null));
        await AssertRefusedAsync(() => EraseNetworkAsync(owner, At(1962, 3), reason: "  "));
        await AssertRefusedAsync(() => EraseNetworkAsync(owner, At(1962, 3), dryRun: null));
        Assert.Equal(before, await RowAsync(owner, "audit.entries", entry));
    }

    [Fact]
    public async Task A_company_on_legal_hold_is_skipped_until_it_is_released()
    {
        await using var owner = await OwnerAsync();
        var (held, other) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var heldEntry = await SeedEntryAsync(owner, held, "identity.session", Changes(("ip", null, "203.0.113.7")), At(1963, 1));
        var heldGlobal = await SeedGlobalAsync(owner, "identity.session", Changes(("ip", null, "203.0.113.7")), At(1963, 1), held);
        var otherEntry = await SeedEntryAsync(owner, other, "identity.session", Changes(("ip", null, "203.0.113.8")), At(1963, 1));
        var otherGlobal = await SeedGlobalAsync(owner, "identity.session", Changes(("ip", null, "203.0.113.8")), At(1963, 1), other);
        var heldEntryBefore = await RowAsync(owner, "audit.entries", heldEntry);
        var heldGlobalBefore = await RowAsync(owner, "audit.global_entries", heldGlobal);
        // The owner is a superuser, so the hold insert needs no published company; the function reads every hold.
        await TestDatabase.ExecuteAsync(owner, $"INSERT INTO audit.legal_holds (tenant_id, reason) VALUES ('{held}', 'litigation')", Ct);
        try
        {
            var dryRun = await EraseNetworkAsync(owner, At(1963, 3), dryRun: true, tenant: held);
            Assert.Equal((0L, 1L), dryRun["entries"]);
            Assert.Equal((0L, 1L), dryRun["global_entries"]);

            while ((await EraseNetworkAsync(owner, At(1963, 3))).Values.Sum(row => row.Matched) > 0)
            {
            }

            Assert.Equal(heldEntryBefore, await RowAsync(owner, "audit.entries", heldEntry));
            Assert.Equal(heldGlobalBefore, await RowAsync(owner, "audit.global_entries", heldGlobal));
            await AssertChangesAsync(owner, "audit.entries", otherEntry, Changes(("ip", null, Erased)));
            await AssertChangesAsync(owner, "audit.global_entries", otherGlobal, Changes(("ip", null, Erased)));

            await TestDatabase.ExecuteAsync(owner, $"DELETE FROM audit.legal_holds WHERE tenant_id = '{held}'", Ct);
            await EraseNetworkAsync(owner, At(1963, 3));
            await AssertChangesAsync(owner, "audit.entries", heldEntry, Changes(("ip", null, Erased)));
            await AssertChangesAsync(owner, "audit.global_entries", heldGlobal, Changes(("ip", null, Erased)));
        }
        finally
        {
            await TestDatabase.ExecuteAsync(owner, $"DELETE FROM audit.legal_holds WHERE tenant_id = '{held}'", Ct);
        }
    }

    [Fact]
    public async Task The_erasure_is_recorded_in_the_ledger_and_a_second_run_finds_nothing()
    {
        await using var owner = await OwnerAsync();
        var tenant = Guid.CreateVersion7();
        var entry = await SeedEntryAsync(owner, tenant, "identity.session", Changes(
            ("ip", null, "203.0.113.7"), ("userAgent", null, "probe/1.0")), At(1964, 1));
        var runId = $"net-{Guid.NewGuid():N}";

        var first = await EraseNetworkAsync(owner, At(1964, 3), tenant: tenant, runId: runId);

        Assert.Equal(1L, first["entries"].Matched);
        var ledger = await LedgerAsync(owner, $"entity_type = 'AuditRetention' AND correlation_id = '{runId}'");
        var (id, action, userId, json) = Assert.Single(ledger);
        Assert.Equal(7, id.Version);
        Assert.Equal("NetworkErased", action);
        Assert.Null(userId);
        Assert.DoesNotContain("203.0.113.7", json, StringComparison.Ordinal);
        var fields = ShapedFields(json);
        Assert.Equal("1", fields["entries"]);
        Assert.Equal(Reason, fields["reason"]);
        Assert.False(string.IsNullOrEmpty(fields["operator"]));
        Assert.False(string.IsNullOrEmpty(fields["cutoff"]));

        var second = await EraseNetworkAsync(owner, At(1964, 3), tenant: tenant, runId: runId);

        Assert.Equal(0L, second["entries"].Matched);
        Assert.Equal(0L, second["global_entries"].Matched);
        Assert.Equal(0L, (await EraseNetworkAsync(owner, At(1964, 3), dryRun: true, tenant: tenant))["entries"].Matched);
        // Each applied call records itself, the empty one included; the first row is what it was.
        Assert.Equal(2, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM audit.global_entries WHERE correlation_id = '{runId}'", Ct));
        Assert.Equal("1", ShapedFields(Assert.Single(await LedgerAsync(owner, $"id = '{id}'")).Changes)["entries"]);
        await AssertChangesAsync(owner, "audit.entries", entry, Changes(("ip", null, Erased), ("userAgent", null, Erased)));

        await using var maintainer = await MaintainerAsync(tenant);
        await AssertRestrictedAsync(maintainer, $"UPDATE audit.global_entries SET changes = '[]' WHERE id = '{id}'");
        await AssertRestrictedAsync(maintainer, $"DELETE FROM audit.global_entries WHERE id = '{id}'");
    }

    [Fact]
    public async Task The_runtime_role_cannot_call_network_erasure()
    {
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, TenantId.New(), Ct);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(
            app, "SELECT * FROM audit.erase_network_before(now() - interval '1 day', 'r', true)", Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);

        await using var owner = await OwnerAsync();
        Assert.Equal(
            ["False"],
            await TestDatabase.StringsAsync(
                owner,
                "SELECT has_function_privilege('erpcore_app', 'audit.erase_network_before(timestamptz, text, boolean, integer, uuid, text)'::regprocedure, 'EXECUTE')",
                Ct));
    }

    [Fact]
    public async Task Network_erasure_works_in_batches_oldest_first_across_companies()
    {
        await using var owner = await OwnerAsync();
        var (companyA, companyB) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        // The window sits before every other test's rows and the fresh row after every other test's cutoff, so the call
        // count never depends on what a sibling test left behind (the 1966 window swept up their raw-ip leftovers).
        Guid[] old =
        [
            await SeedEntryAsync(owner, companyA, "identity.session", Changes(("ip", null, "203.0.113.7")), At(1960, 1)),
            await SeedEntryAsync(owner, companyB, "identity.session", Changes(("ip", null, "203.0.113.7")), At(1960, 2)),
            await SeedEntryAsync(owner, companyA, "identity.session", Changes(("ip", null, "203.0.113.7")), At(1960, 3)),
        ];
        var oldGlobal = await SeedGlobalAsync(owner, "identity.session", Changes(("ip", null, "203.0.113.7")), At(1960, 1), entityTenant: null);
        var fresh = await SeedEntryAsync(owner, companyB, "identity.session", Changes(("ip", null, "203.0.113.7")), At(1966, 6));

        var calls = 0;
        while (true)
        {
            var result = await EraseNetworkAsync(owner, At(1960, 5), batch: 1);
            Assert.True(result["entries"].Matched <= 1, "a batch of 1 erases at most one entry per call");
            Assert.True(result["global_entries"].Matched <= 1, "a batch of 1 erases at most one global row per call");
            if (result.Values.Sum(row => row.Matched) == 0)
            {
                break;
            }

            // The batch is per table: the one global row rides with the first call instead of taking a call of its own.
            if (calls == 0)
            {
                Assert.Equal(1L, result["global_entries"].Matched);
            }

            // Oldest first across companies: call k erases exactly the k-th oldest entry, the later ones still raw.
            await AssertChangesAsync(owner, "audit.entries", old[calls], Changes(("ip", null, Erased)));
            for (var i = calls + 1; i < old.Length; i++)
            {
                await AssertChangesAsync(owner, "audit.entries", old[i], Changes(("ip", null, "203.0.113.7")));
            }

            calls++;
        }

        // 3 entries at one per call take 3 calls; the global row is batched separately and adds none.
        Assert.Equal(old.Length, calls);
        await AssertChangesAsync(owner, "audit.global_entries", oldGlobal, Changes(("ip", null, Erased)));
        await AssertChangesAsync(owner, "audit.entries", fresh, Changes(("ip", null, "203.0.113.7")));
    }

    private Task<NpgsqlConnection> OwnerAsync() => TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);

    /// <summary>The maintainer itself, reached the only way there is: a superuser's <c>SET ROLE</c>, with a company published.</summary>
    private async Task<NpgsqlConnection> MaintainerAsync(Guid tenant)
    {
        var connection = await OwnerAsync();
        await TestDatabase.ExecuteAsync(connection, $"SET ROLE {Maintainer}; SELECT set_config('app.tenant_id', '{tenant}', false);", Ct);
        return connection;
    }

    private static DateTimeOffset At(int year, int month) => new(year, month, 1, 0, 0, 0, TimeSpan.Zero);

    private static string Changes(params (string Field, string? Old, string? New)[] changes) =>
        JsonSerializer.Serialize(changes.Select(change => new { field = change.Field, old = change.Old, @new = change.New }));

    private static async Task<Guid> SeedEntryAsync(NpgsqlConnection owner, Guid tenant, string entityType, string changes, DateTimeOffset occurredAt)
    {
        var id = Guid.CreateVersion7();
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO audit.entries (id, tenant_id, entity_type, entity_id, action, changes, user_id, occurred_at, correlation_id)
            VALUES (@id, @tenant, @type, @entity, 'Updated', @changes, @user, @at, 'corr-1')
            """,
            owner);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("tenant", tenant);
        command.Parameters.AddWithValue("type", entityType);
        command.Parameters.AddWithValue("entity", Guid.NewGuid().ToString());
        command.Parameters.Add(new NpgsqlParameter("changes", NpgsqlDbType.Jsonb) { Value = changes });
        command.Parameters.AddWithValue("user", Guid.NewGuid());
        command.Parameters.AddWithValue("at", occurredAt);
        await command.ExecuteNonQueryAsync(Ct);
        return id;
    }

    private static async Task<Guid> SeedGlobalAsync(NpgsqlConnection owner, string entityType, string changes, DateTimeOffset occurredAt, Guid? entityTenant)
    {
        var id = Guid.CreateVersion7();
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO audit.global_entries (id, entity_type, entity_id, action, changes, user_id, entity_tenant_id, occurred_at, correlation_id)
            VALUES (@id, @type, @entity, 'Updated', @changes, NULL, @tenant, @at, 'corr-1')
            """,
            owner);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("type", entityType);
        command.Parameters.AddWithValue("entity", Guid.NewGuid().ToString());
        command.Parameters.Add(new NpgsqlParameter("changes", NpgsqlDbType.Jsonb) { Value = changes });
        command.Parameters.Add(new NpgsqlParameter("tenant", NpgsqlDbType.Uuid) { Value = (object?)entityTenant ?? DBNull.Value });
        command.Parameters.AddWithValue("at", occurredAt);
        await command.ExecuteNonQueryAsync(Ct);
        return id;
    }

    /// <summary>One call of <c>audit.erase_network_before</c>; a null cutoff is the database's <c>now()</c>, a null dry run is refused.</summary>
    private static async Task<Dictionary<string, (long Matched, long HeldTenants)>> EraseNetworkAsync(
        NpgsqlConnection owner,
        DateTimeOffset? cutoff,
        bool? dryRun = false,
        int batch = 10000,
        Guid? tenant = null,
        string? reason = Reason,
        string? runId = "run-net-1")
    {
        await using var command = new NpgsqlCommand(
            "SELECT table_name, matched, held_tenants FROM audit.erase_network_before(COALESCE(@cutoff, now()), @reason, @dry, @batch, @tenant, @run)",
            owner);
        command.Parameters.Add(new NpgsqlParameter("cutoff", NpgsqlDbType.TimestampTz) { Value = (object?)cutoff ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter("reason", NpgsqlDbType.Text) { Value = (object?)reason ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter("dry", NpgsqlDbType.Boolean) { Value = (object?)dryRun ?? DBNull.Value });
        command.Parameters.AddWithValue("batch", batch);
        command.Parameters.Add(new NpgsqlParameter("tenant", NpgsqlDbType.Uuid) { Value = (object?)tenant ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter("run", NpgsqlDbType.Text) { Value = (object?)runId ?? DBNull.Value });
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var result = new Dictionary<string, (long, long)>();
        while (await reader.ReadAsync(Ct))
        {
            result[reader.GetString(0)] = (reader.GetInt64(1), reader.GetInt64(2));
        }

        return result;
    }

    private static async Task<List<(Guid Id, string Action, Guid? UserId, string Changes)>> LedgerAsync(NpgsqlConnection owner, string where)
    {
        await using var command = new NpgsqlCommand($"SELECT id, action, user_id, changes::text FROM audit.global_entries WHERE {where}", owner);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var rows = new List<(Guid, string, Guid?, string)>();
        while (await reader.ReadAsync(Ct))
        {
            rows.Add((reader.GetGuid(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetGuid(2), reader.GetString(3)));
        }

        return rows;
    }

    /// <summary>Every element is <c>{field, old, new}</c>, the shape the trail's reader expects; returns field → new.</summary>
    private static Dictionary<string, string?> ShapedFields(string json)
    {
        using var document = JsonDocument.Parse(json);
        var fields = new Dictionary<string, string?>();
        foreach (var element in document.RootElement.EnumerateArray())
        {
            Assert.Equal(["field", "new", "old"], element.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
            fields[element.GetProperty("field").GetString()!] = element.GetProperty("new").GetString();
        }

        return fields;
    }

    /// <summary>Compares through jsonb, which normalises key order, spacing and escapes on both sides.</summary>
    private static async Task AssertChangesAsync(NpgsqlConnection owner, string table, Guid id, string expected)
    {
        await using var command = new NpgsqlCommand("SELECT @expected::jsonb::text", owner);
        command.Parameters.AddWithValue("expected", expected);
        Assert.Equal((string)(await command.ExecuteScalarAsync(Ct))!, await ChangesAsync(owner, table, id));
    }

    private static Task<string> ChangesAsync(NpgsqlConnection owner, string table, Guid id) =>
        SingleAsync(owner, $"SELECT changes::text FROM {table} WHERE id = '{id}'");

    private static Task<string> RowAsync(NpgsqlConnection owner, string table, Guid id) =>
        SingleAsync(owner, $"SELECT to_jsonb(e)::text FROM {table} e WHERE id = '{id}'");

    private static Task<string> RowWithoutChangesAsync(NpgsqlConnection owner, string table, Guid id) =>
        SingleAsync(owner, $"SELECT (to_jsonb(e) - 'changes')::text FROM {table} e WHERE id = '{id}'");

    private static async Task<string> SingleAsync(NpgsqlConnection owner, string sql) =>
        Assert.Single(await TestDatabase.StringsAsync(owner, sql, Ct));

    private static async Task AssertRefusedAsync(Func<Task> call)
    {
        var refused = await Assert.ThrowsAsync<PostgresException>(call);
        Assert.Equal(PostgresErrorCodes.InvalidParameterValue, refused.SqlState);
    }

    private static async Task AssertRestrictedAsync(NpgsqlConnection connection, string sql)
    {
        var refused = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(connection, sql, Ct));
        Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
    }
}
