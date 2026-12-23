using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.SharedKernel;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// The stock count list filters by status, warehouse and period; one count reads back with its lines,
/// counted, expected and their difference; both stay inside the company that owns the count (GAP-02).
/// </summary>
public sealed class CountReadTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Today(int days) =>
        CompanyTime.Today(DateTimeOffset.UtcNow, "Europe/Warsaw").AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _client = (await host.OpenCompanyAsync("count-read")).Browser;
    }

    public ValueTask DisposeAsync()
    {
        _client.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task A_posted_count_reads_back_with_counted_expected_and_difference()
    {
        var (warehouse, product) = await StockedAsync(_client);
        var count = await DraftCountAsync(_client, warehouse, product, "7");
        var draft = await _client.GetFromJsonAsync<JsonElement>($"/api/inventory/counts/{count}", Ct);
        var draftLine = draft.GetProperty("lines")[0];
        Assert.Equal("draft", draft.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, draftLine.GetProperty("expectedQuantity").ValueKind);
        Assert.Equal(JsonValueKind.Null, draftLine.GetProperty("difference").ValueKind);

        Assert.Equal(HttpStatusCode.OK, (await BffHarness.PostJsonAsync(_client, $"/api/inventory/counts/{count}/post", new { })).StatusCode);

        var posted = await _client.GetFromJsonAsync<JsonElement>($"/api/inventory/counts/{count}", Ct);
        var line = posted.GetProperty("lines")[0];
        Assert.Equal("posted", posted.GetProperty("status").GetString());
        Assert.Equal(product, line.GetProperty("productId").GetGuid());
        Assert.Equal(7m, StockPostingTests.Amount(line.GetProperty("countedQuantity")));
        Assert.Equal(10m, StockPostingTests.Amount(line.GetProperty("expectedQuantity")));
        Assert.Equal(-3m, StockPostingTests.Amount(line.GetProperty("difference")));
    }

    [Fact]
    public async Task The_list_filters_by_status_warehouse_and_period()
    {
        var (warehouse, product) = await StockedAsync(_client);
        var (other, otherProduct) = await StockedAsync(_client);
        var posted = await DraftCountAsync(_client, warehouse, product, "9");
        Assert.Equal(HttpStatusCode.OK, (await BffHarness.PostJsonAsync(_client, $"/api/inventory/counts/{posted}/post", new { })).StatusCode);
        var draft = await DraftCountAsync(_client, warehouse, product, "8");
        var elsewhere = await DraftCountAsync(_client, other, otherProduct, "1");

        Assert.Equal([draft, posted], await IdsAsync($"/api/inventory/counts?warehouseId={warehouse}"));
        Assert.Equal([draft], await IdsAsync($"/api/inventory/counts?warehouseId={warehouse}&status=draft"));
        Assert.Equal([posted], await IdsAsync($"/api/inventory/counts?warehouseId={warehouse}&status=posted"));
        Assert.Equal([elsewhere], await IdsAsync($"/api/inventory/counts?warehouseId={other}"));
        Assert.Equal(
            [draft, posted],
            await IdsAsync($"/api/inventory/counts?warehouseId={warehouse}&from={Today(-1)}&to={Today(1)}"));
        Assert.Empty(await IdsAsync($"/api/inventory/counts?warehouseId={warehouse}&to={Today(-1)}"));
        Assert.Equal([draft, posted], await IdsAsync($"/api/inventory/counts?warehouseId={warehouse}&to=9999-12-31"));
        Assert.Empty(await IdsAsync($"/api/inventory/counts?warehouseId={warehouse}&from={Today(1)}"));

        var startedOn = (await _client.GetFromJsonAsync<JsonElement>($"/api/inventory/counts?warehouseId={warehouse}", Ct))
            .EnumerateArray()
            .Select(item => CompanyTime.Today(item.GetProperty("createdAt").GetDateTimeOffset(), "Europe/Warsaw"))
            .Distinct()
            .ToArray();
        if (startedOn is [var day])
        {
            var only = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            Assert.Equal([draft, posted], await IdsAsync($"/api/inventory/counts?warehouseId={warehouse}&from={only}&to={only}"));
        }

        var summary = (await _client.GetFromJsonAsync<JsonElement>($"/api/inventory/counts?warehouseId={warehouse}&status=posted", Ct))[0];
        Assert.Equal(1, summary.GetProperty("lineCount").GetInt32());
        Assert.NotEqual(JsonValueKind.Null, summary.GetProperty("documentId").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, summary.GetProperty("postedAt").ValueKind);
    }

    [Fact]
    public async Task An_unknown_status_or_a_reversed_period_is_refused()
    {
        var status = await _client.GetAsync("/api/inventory/counts?status=open", Ct);
        var period = await _client.GetAsync($"/api/inventory/counts?from={Today(1)}&to={Today(-1)}", Ct);

        foreach (var response in new[] { status, period })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
            Assert.Equal("inventory.request_invalid", problem.RootElement.GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task Another_company_neither_lists_nor_reads_the_count()
    {
        var (warehouse, product) = await StockedAsync(_client);
        var count = await DraftCountAsync(_client, warehouse, product, "4");
        using var stranger = (await host.OpenCompanyAsync("count-read-other")).Browser;

        var read = await stranger.GetAsync($"/api/inventory/counts/{count}", Ct);
        var list = await stranger.GetFromJsonAsync<JsonElement>("/api/inventory/counts", Ct);

        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
        Assert.DoesNotContain(count, list.EnumerateArray().Select(item => item.GetProperty("id").GetGuid()));
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/inventory/counts/{Guid.NewGuid()}", Ct)).StatusCode);
    }

    private async Task<Guid[]> IdsAsync(string path)
    {
        var response = await _client.GetAsync(path, Ct);
        Assert.True(
            response.StatusCode == HttpStatusCode.OK,
            $"{path} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        return [.. body.EnumerateArray().Select(item => item.GetProperty("id").GetGuid())];
    }

    private static async Task<(Guid Warehouse, Guid Product)> StockedAsync(HttpClient client)
    {
        var warehouse = await CreatedAsync(
            client,
            "/api/inventory/warehouses",
            new { code = $"W{Guid.NewGuid():N}"[..9], name = "Main", isActive = true });
        var product = await CreatedAsync(
            client,
            "/api/metadata/records/product",
            new
            {
                data = new Dictionary<string, object?>
                {
                    ["code"] = $"P{Guid.NewGuid():N}"[..9],
                    ["name"] = "Widget",
                    ["kind"] = "goods",
                    ["unit"] = "C62",
                    ["vatRate"] = "23",
                    ["isActive"] = true,
                },
            });
        Assert.Equal(
            HttpStatusCode.Created,
            (await BffHarness.PostJsonAsync(
                client,
                "/api/inventory/receipts",
                new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "10", unitCost = "10" } } }))
                .StatusCode);
        return (warehouse, product);
    }

    private static Task<Guid> DraftCountAsync(HttpClient client, Guid warehouse, Guid product, string counted) =>
        CreatedAsync(
            client,
            "/api/inventory/counts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = counted } } });

    private static async Task<Guid> CreatedAsync(HttpClient client, string path, object body)
    {
        var response = await BffHarness.PostJsonAsync(client, path, body);
        Assert.True(
            response.StatusCode == HttpStatusCode.Created,
            $"{path} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }
}
