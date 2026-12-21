using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// Two issues of the last unit at the same time: the balance row is locked, so exactly one sees the unit and takes it; the other waits,
/// then reads zero and is refused with <c>inventory.insufficient_stock</c>. The balance ends at zero.
/// </summary>
public sealed class StockConcurrencyTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"stock-concurrency-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task Only_one_of_two_concurrent_last_unit_issues_succeeds()
    {
        var warehouse = await CreatedAsync(
            "/api/inventory/warehouses",
            new { code = "MAIN", name = "Main", isActive = true });
        var product = await CreatedAsync(
            "/api/metadata/records/product",
            new
            {
                data = new Dictionary<string, object?>
                {
                    ["code"] = "P-1",
                    ["name"] = "Widget",
                    ["kind"] = "goods",
                    ["unit"] = "C62",
                    ["vatRate"] = "23",
                    ["isActive"] = true,
                },
            });

        Assert.Equal(
            HttpStatusCode.Created,
            (await _harness.PostJsonAsync(
                "/api/inventory/receipts",
                new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "1", unitCost = "10" } } })).StatusCode);

        // Two separate HTTP requests run in two DI scopes and two connections: the row lock is the only thing that serializes them.
        var issues = await Task.WhenAll(
            IssueAsync(warehouse, product),
            IssueAsync(warehouse, product));

        Assert.Single(issues, issue => issue.StatusCode == HttpStatusCode.Created);
        var refused = issues.Single(issue => issue.StatusCode == HttpStatusCode.Conflict);
        using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync(Ct));
        Assert.Equal("inventory.insufficient_stock", problem.RootElement.GetProperty("code").GetString());

        var balance = await _harness.Client.GetFromJsonAsync<JsonElement>(
            $"/api/inventory/balances?warehouseId={warehouse}&productId={product}",
            Ct);
        Assert.Equal(0m, StockPostingTests.Amount(balance.GetProperty("quantity")));
        Assert.Equal(0.00m, StockPostingTests.Amount(balance.GetProperty("totalCost")));
    }

    private Task<HttpResponseMessage> IssueAsync(Guid warehouse, Guid product) =>
        _harness.PostJsonAsync(
            "/api/inventory/issues",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "1" } } });

    private async Task<Guid> CreatedAsync(string path, object body)
    {
        var response = await _harness.PostJsonAsync(path, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }
}
