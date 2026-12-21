using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using Npgsql;

namespace ErpCore.IntegrationTests.Ledger;

/// <summary>
/// Ledger writes that race on a unique key: two accounts with one code, two first mappings of one role, and two reversals
/// of one entry. One wins and the other answers a 409 with a code, never a 500. The race is forced with <see cref="TableLockRace"/>,
/// so both requests have made their "is it there yet?" check before either writes.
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
    public async Task Two_accounts_with_one_code_at_once_give_one_account_and_one_409()
    {
        var responses = await TableLockRace.RunAsync(
            postgres.MigrationsConnectionString,
            "ledger.accounts",
            Ct,
            () => _sales.PostJsonAsync("/api/ledger/accounts", new { code = "999", name = "Race A", type = "expense" }),
            () => _sales.PostJsonAsync("/api/ledger/accounts", new { code = "999", name = "Race B", type = "expense" }));

        await AssertOneWonAndOneConflictedAsync(responses, HttpStatusCode.Created, "ledger.code_taken");
    }

    [Fact]
    public async Task Two_first_mappings_of_one_role_at_once_give_one_mapping_and_one_409()
    {
        // A company's chart is provisioned with its first posting, so the test brings its own active account.
        Assert.Equal(
            HttpStatusCode.Created,
            (await _sales.PostJsonAsync("/api/ledger/accounts", new { code = "998", name = "Race target", type = "expense" })).StatusCode);

        var responses = await TableLockRace.RunAsync(
            postgres.MigrationsConnectionString,
            "ledger.account_roles",
            Ct,
            () => _sales.PutJsonAsync("/api/ledger/roles/race.role", new { accountCode = "998" }),
            () => _sales.PutJsonAsync("/api/ledger/roles/race.role", new { accountCode = "998" }));

        await AssertOneWonAndOneConflictedAsync(responses, HttpStatusCode.OK, "ledger.write_contended");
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

        var responses = await TableLockRace.RunAsync(
            postgres.MigrationsConnectionString,
            "ledger.journal_entries",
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
        var conflict = responses.Single(response => response.StatusCode == HttpStatusCode.Conflict);
        using var problem = JsonDocument.Parse(await conflict.Content.ReadAsStringAsync(Ct));
        Assert.Equal(code, problem.RootElement.GetProperty("code").GetString());
    }
}
