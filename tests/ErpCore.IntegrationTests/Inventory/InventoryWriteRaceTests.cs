using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// Two inventory writes that race: the first settings row of a company, and two updates of one warehouse read at the same
/// version. One wins and the other answers a 409 with a code, never a 500. The race is forced with <see cref="TableLockRace"/>.
/// </summary>
public sealed class InventoryWriteRaceTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _client = (await host.OpenCompanyAsync("inventory-race")).Browser;
    }

    public ValueTask DisposeAsync()
    {
        _client.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Two_first_settings_saves_at_once_give_one_row_and_one_409()
    {
        var responses = await TableLockRace.RunAsync(
            postgres.MigrationsConnectionString,
            "inventory.settings",
            Ct,
            () => BffHarness.PutJsonAsync(_client, "/api/inventory/settings", new { allowNegativeStock = true }),
            () => BffHarness.PutJsonAsync(_client, "/api/inventory/settings", new { allowNegativeStock = false }));

        await AssertOneWonAndOneConflictedAsync(responses, "inventory.write_contended");
    }

    [Fact]
    public async Task Two_updates_of_one_warehouse_at_once_give_one_update_and_one_stale_409()
    {
        var created = await BffHarness.PostJsonAsync(
            _client,
            "/api/inventory/warehouses",
            new { code = "MAIN", name = "Main", isActive = true });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        var responses = await TableLockRace.RunAsync(
            postgres.MigrationsConnectionString,
            "inventory.warehouses",
            Ct,
            () => BffHarness.PutJsonAsync(_client, $"/api/inventory/warehouses/{id}", new { code = "MAIN", name = "Main A", isActive = true }),
            () => BffHarness.PutJsonAsync(_client, $"/api/inventory/warehouses/{id}", new { code = "MAIN", name = "Main B", isActive = true }));

        await AssertOneWonAndOneConflictedAsync(responses, "inventory.warehouse_stale");
    }

    private static async Task AssertOneWonAndOneConflictedAsync(HttpResponseMessage[] responses, string code)
    {
        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.Conflict],
            responses.Select(response => response.StatusCode).OrderBy(status => (int)status).ToArray());
        var conflict = responses.Single(response => response.StatusCode == HttpStatusCode.Conflict);
        using var problem = JsonDocument.Parse(await conflict.Content.ReadAsStringAsync(Ct));
        Assert.Equal(code, problem.RootElement.GetProperty("code").GetString());
    }
}
