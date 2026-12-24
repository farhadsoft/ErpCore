using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>
/// Two price writes that race on a unique key: one wins and the other answers a 409 with a code, never a 500. The race is
/// forced with <see cref="TableLockRace"/>, so both requests have read before either writes.
/// </summary>
public sealed class PriceWriteRaceTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _client = (await host.OpenCompanyAsync("prices")).Browser;
    }

    public ValueTask DisposeAsync()
    {
        _client.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Two_default_price_lists_created_at_once_give_one_list_and_one_409()
    {
        var responses = await TableLockRace.RunAsync(
            postgres.MigrationsConnectionString,
            "catalog.price_lists",
            Ct,
            () => BffHarness.PostJsonAsync(_client, "/api/catalog/price-lists", new { name = "Retail", isDefault = true }),
            () => BffHarness.PostJsonAsync(_client, "/api/catalog/price-lists", new { name = "Wholesale", isDefault = true }));

        await AssertOneWonAndOneConflictedAsync(responses, HttpStatusCode.Created);
        var lists = await _client.GetFromJsonAsync<JsonElement>("/api/catalog/price-lists", Ct);
        Assert.Single(lists.EnumerateArray(), list => list.GetProperty("isDefault").GetBoolean());
    }

    [Fact]
    public async Task Two_first_prices_for_the_same_product_and_date_are_serialised_by_the_price_lock_and_both_answer_200()
    {
        // Since GH #775 B1 every price write takes the company price lock first, so the unique-key race can no longer
        // reach the database: the second write waits, then replaces the first. No 409 and no 500.
        var list = await CreatePriceListAsync("Retail");
        var product = await CreateProductAsync("P-1");

        var responses = await Task.WhenAll(SetPriceAsync(list, product, "10.00"), SetPriceAsync(list, product, "12.00"));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        var lists = await _client.GetFromJsonAsync<JsonElement>("/api/catalog/price-lists", Ct);
        Assert.Contains(lists.EnumerateArray(), item => item.GetProperty("id").GetGuid() == list);
    }

    private static async Task AssertOneWonAndOneConflictedAsync(HttpResponseMessage[] responses, HttpStatusCode won)
    {
        Assert.Equal(
            [won, HttpStatusCode.Conflict],
            responses.Select(response => response.StatusCode).OrderBy(status => (int)status).ToArray());
        var conflict = responses.Single(response => response.StatusCode == HttpStatusCode.Conflict);
        using var problem = JsonDocument.Parse(await conflict.Content.ReadAsStringAsync(Ct));
        Assert.Equal("catalog.write_contended", problem.RootElement.GetProperty("code").GetString());
    }

    private async Task<HttpResponseMessage> SetPriceAsync(Guid list, Guid product, string unitPrice)
    {
        // The race is about one product and date; the date rule (GH #775) is tested in PriceSettingTests.
        await BffHarness.PutJsonAsync(_client, "/api/catalog/price-settings", new { allowPastDates = true });
        return await BffHarness.PutJsonAsync(
            _client,
            $"/api/catalog/price-lists/{list}/items",
            new { productId = product, unitPrice, validFrom = "2026-01-01" });
    }

    private async Task<Guid> CreatePriceListAsync(string name)
    {
        var response = await BffHarness.PostJsonAsync(_client, "/api/catalog/price-lists", new { name, isDefault = false });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<Guid> CreateProductAsync(string code)
    {
        var response = await BffHarness.PostJsonAsync(
            _client,
            "/api/metadata/records/product",
            new
            {
                data = new Dictionary<string, object?>
                {
                    ["code"] = code,
                    ["name"] = "Widget",
                    ["kind"] = "goods",
                    ["unit"] = "C62",
                    ["vatRate"] = "23",
                    ["isActive"] = true,
                },
            });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }
}
