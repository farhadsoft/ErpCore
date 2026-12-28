using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using Npgsql;

namespace ErpCore.IntegrationTests.Ledger;

/// <summary>
/// Ledger writes that lose on a unique key answer a 409 with a code, never a 500. Accounts and roles are written under the company's
/// chart lock, so two requests can no longer meet there (LedgerChartMergeTests proves the lock); the index still answers a writer
/// that does not take it. Two reversals of one entry take no lock and are raced with <see cref="TableLockRace"/>.
/// </summary>
public sealed class LedgerWriteRaceTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "ledger-race");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task An_account_code_taken_past_the_lock_is_a_409()
    {
        var response = await AgainstAnUncommittedRowAsync(
            "INSERT INTO ledger.accounts (id, tenant_id, code, name, type, is_active) VALUES (@id, @tenant, '999', 'Race A', 'expense', true)",
            () => _sales.PostJsonAsync("/api/ledger/accounts", new { code = "999", name = "Race B", type = "expense" }));

        await AssertConflictAsync(response, "ledger.code_taken");
    }

    [Fact]
    public async Task A_role_mapped_past_the_lock_is_a_409()
    {
        // A company's chart is provisioned with its first posting, so the test brings its own active account.
        Assert.Equal(
            HttpStatusCode.Created,
            (await _sales.PostJsonAsync("/api/ledger/accounts", new { code = "998", name = "Race target", type = "expense" })).StatusCode);

        var response = await AgainstAnUncommittedRowAsync(
            "INSERT INTO ledger.account_roles (id, tenant_id, role, account_code) VALUES (@id, @tenant, 'race.role', '998')",
            () => _sales.PutJsonAsync("/api/ledger/roles/race.role", new { accountCode = "998" }));

        await AssertConflictAsync(response, "ledger.write_contended");
    }

    [Fact]
    public async Task Two_reversals_of_one_entry_at_once_give_one_reversal_and_one_409()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, product, 5m, 10.00m));
        var invoice = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m);
        JsonElement posted = default;
        await _sales.TrackedAsync(async () => posted = await _sales.PostAndReadAsync(invoice));
        var entries = await _sales.Client.GetFromJsonAsync<JsonElement>(
            $"/api/ledger/entries?sourceType=sales.invoice&sourceId={posted.GetProperty("id").GetGuid()}",
            Ct);
        var original = Assert.Single(entries.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid();

        // Both have found no reversal yet and wait for the company's chart lock, which every writer of the journal takes first.
        var responses = await TableLockRace.RunBehindAsync(
            postgres.MigrationsConnectionString,
            $"SELECT pg_advisory_xact_lock(hashtext('{_sales.Tenant.Value}'))",
            Ct,
            () => _sales.PostJsonAsync($"/api/ledger/entries/{original}/reverse", new { date = "2026-11-29" }),
            () => _sales.PostJsonAsync($"/api/ledger/entries/{original}/reverse", new { date = "2026-11-29" }));

        await AssertOneWonAndOneConflictedAsync(responses, HttpStatusCode.OK, "ledger.already_reversed");
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var reversals = new NpgsqlCommand(
            "SELECT count(*) FROM ledger.journal_entries WHERE source_type = 'sales.invoice.reversal' AND source_event_id = @original",
            owner);
        reversals.Parameters.AddWithValue("original", original);
        Assert.Equal(1L, await reversals.ExecuteScalarAsync(Ct));
    }

    private static async Task AssertOneWonAndOneConflictedAsync(HttpResponseMessage[] responses, HttpStatusCode won, string code)
    {
        Assert.Equal(
            [won, HttpStatusCode.Conflict],
            responses.Select(response => response.StatusCode).OrderBy(status => (int)status).ToArray());
        await AssertConflictAsync(responses.Single(response => response.StatusCode == HttpStatusCode.Conflict), code);
    }

    private static async Task AssertConflictAsync(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal(code, problem.RootElement.GetProperty("code").GetString());
    }

    /// <summary>
    /// Holds the row uncommitted in a session that skips the company lock, lets the request run into the unique index, then commits.
    /// </summary>
    private async Task<HttpResponseMessage> AgainstAnUncommittedRowAsync(string insert, Func<Task<HttpResponseMessage>> write)
    {
        await using var holder = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _sales.Tenant, Ct);
        await using var transaction = await holder.BeginTransactionAsync(Ct);
        await using (var command = new NpgsqlCommand(insert, holder, transaction))
        {
            command.Parameters.AddWithValue("id", Guid.CreateVersion7());
            command.Parameters.AddWithValue("tenant", _sales.Tenant.Value);
            await command.ExecuteNonQueryAsync(Ct);
        }

        var request = write();
        await using var watcher = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await Eventually.UntilAsync(
            async ct =>
            {
                Assert.False(request.IsCompleted, "The write finished without waiting on the unique index.");
                await using var command = new NpgsqlCommand(
                    "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND @holder = ANY(pg_blocking_pids(pid))",
                    watcher);
                command.Parameters.AddWithValue("holder", holder.ProcessID);
                return (long)(await command.ExecuteScalarAsync(ct))!;
            },
            waiting => waiting >= 1,
            "the write waiting on the unique index",
            Ct,
            TestTimeouts.Scaled(TimeSpan.FromSeconds(15)));
        await transaction.CommitAsync(Ct);
        return await request;
    }
}
