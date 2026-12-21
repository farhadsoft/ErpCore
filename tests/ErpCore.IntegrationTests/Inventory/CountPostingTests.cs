using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// Posting a stock count locks the count row and re-checks its status inside the posting transaction, and the adjustment movements
/// carry the count's own source key. Two concurrent posts therefore adjust the stock once, the loser answers 409
/// <c>inventory.count_posted</c>, and a failure after the movements are tracked persists nothing.
/// </summary>
public sealed class CountPostingTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private HttpClient _client = null!;

    private TenantId _tenant;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = await host.EnsureStartedAsync(postgres);
        var company = await host.OpenCompanyAsync("count");
        _client = company.Browser;
        _tenant = company.Tenant;
    }

    public ValueTask DisposeAsync()
    {
        _client.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Two_concurrent_posts_of_one_count_adjust_the_stock_once()
    {
        var (warehouse, product) = await StockedAsync();
        var count = await DraftCountAsync(warehouse, product, 7m);

        var posts = await Task.WhenAll(
            PostAsync($"/api/inventory/counts/{count}/post", new { }),
            PostAsync($"/api/inventory/counts/{count}/post", new { }));

        Assert.Single(posts, response => response.StatusCode == HttpStatusCode.OK);
        var refused = posts.Single(response => response.StatusCode == HttpStatusCode.Conflict);
        using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync(Ct));
        Assert.Equal("inventory.count_posted", problem.RootElement.GetProperty("code").GetString());

        Assert.Equal(7m, await BalanceQuantityAsync(warehouse, product));
        Assert.Equal(1, await CountAdjustmentsAsync(product));
    }

    [Fact]
    public async Task A_repeat_post_of_the_same_count_is_refused()
    {
        var (warehouse, product) = await StockedAsync();
        var count = await DraftCountAsync(warehouse, product, 7m);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync($"/api/inventory/counts/{count}/post", new { })).StatusCode);

        var repeat = await PostAsync($"/api/inventory/counts/{count}/post", new { });

        Assert.Equal(HttpStatusCode.Conflict, repeat.StatusCode);
        using var problem = JsonDocument.Parse(await repeat.Content.ReadAsStringAsync(Ct));
        Assert.Equal("inventory.count_posted", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(1, await CountAdjustmentsAsync(product));
    }

    [Fact]
    public async Task The_adjustment_names_the_count_it_belongs_to()
    {
        var (warehouse, product) = await StockedAsync();
        var count = await DraftCountAsync(warehouse, product, 7m);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync($"/api/inventory/counts/{count}/post", new { })).StatusCode);

        await using var owner = new NpgsqlConnection(postgres.MigrationsConnectionString);
        await owner.OpenAsync(Ct);
        var keys = await TestDatabase.StringsAsync(
            owner,
            $"""
             SELECT coalesce(source_key, '')
               FROM inventory.stock_movements
              WHERE tenant_id = '{_tenant.Value}' AND product_id = '{product}' AND kind = 'count_adjustment'
             """,
            Ct);
        Assert.Equal($"inventory:count:{count}", Assert.Single(keys));
    }

    [Fact]
    public async Task A_failure_after_the_movements_are_tracked_persists_nothing()
    {
        var (warehouse, product) = await StockedAsync();
        var count = await DraftCountAsync(warehouse, product, 7m);

        await using var owner = new NpgsqlConnection(postgres.MigrationsConnectionString);
        await owner.OpenAsync(Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            """
            CREATE FUNCTION test_fail_count_movement() RETURNS trigger AS $$
            BEGIN RAISE EXCEPTION 'fault injection: the adjustment cannot be saved'; END;
            $$ LANGUAGE plpgsql;
            CREATE TRIGGER test_fail_count_movement BEFORE INSERT ON inventory.stock_movements
              FOR EACH ROW EXECUTE FUNCTION test_fail_count_movement();
            """,
            Ct);
        try
        {
            var failed = await PostAsync($"/api/inventory/counts/{count}/post", new { });
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);

            // The balance, the movement rows and the count's own status are all as they were.
            Assert.Equal(10m, await BalanceQuantityAsync(warehouse, product));
            Assert.Equal(0, await CountAdjustmentsAsync(product));
            var status = await TestDatabase.StringsAsync(
                owner,
                $"SELECT status FROM inventory.stock_counts WHERE id = '{count}'",
                Ct);
            Assert.Equal("draft", Assert.Single(status));
        }
        finally
        {
            await TestDatabase.ExecuteAsync(
                owner,
                "DROP TRIGGER IF EXISTS test_fail_count_movement ON inventory.stock_movements; DROP FUNCTION IF EXISTS test_fail_count_movement();",
                Ct);
        }
    }

    [Fact]
    public async Task A_count_line_for_a_service_is_refused_and_records_nothing()
    {
        var warehouse = await WarehouseAsync();
        var service = await ProductAsync("service");
        var count = await DraftCountAsync(warehouse, service, 3m);

        var posted = await PostAsync($"/api/inventory/counts/{count}/post", new { });

        Assert.Equal(HttpStatusCode.BadRequest, posted.StatusCode);
        using var problem = JsonDocument.Parse(await posted.Content.ReadAsStringAsync(Ct));
        Assert.Equal("inventory.product_not_stocked", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(0, await CountAdjustmentsAsync(service));
        var draft = await _client.GetFromJsonAsync<JsonElement>($"/api/inventory/counts/{count}", Ct);
        Assert.Equal("draft", draft.GetProperty("status").GetString());
    }

    private async Task<(Guid Warehouse, Guid Product)> StockedAsync()
    {
        var warehouse = await WarehouseAsync();
        var product = await ProductAsync("goods");
        Assert.Equal(
            HttpStatusCode.Created,
            (await PostAsync(
                "/api/inventory/receipts",
                new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "10", unitCost = "10" } } }))
                .StatusCode);
        return (warehouse, product);
    }

    private Task<Guid> WarehouseAsync() =>
        CreatedAsync("/api/inventory/warehouses", new { code = $"W{Guid.NewGuid():N}"[..9], name = "Main", isActive = true });

    private Task<Guid> ProductAsync(string kind) =>
        CreatedAsync(
            "/api/metadata/records/product",
            new
            {
                data = new Dictionary<string, object?>
                {
                    ["code"] = $"P{Guid.NewGuid():N}"[..9],
                    ["name"] = "Widget",
                    ["kind"] = kind,
                    ["unit"] = "C62",
                    ["vatRate"] = "23",
                    ["isActive"] = true,
                },
            });

    private async Task<Guid> DraftCountAsync(Guid warehouse, Guid product, decimal counted)
    {
        var created = await PostAsync(
            "/api/inventory/counts",
            new
            {
                warehouseId = warehouse,
                lines = new[] { new { productId = product, countedQuantity = counted.ToString(CultureInfo.InvariantCulture) } },
            });
        Assert.True(
            created.StatusCode == HttpStatusCode.Created,
            $"the count answered {(int) created.StatusCode}: {await created.Content.ReadAsStringAsync(Ct)}");
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<Guid> CreatedAsync(string path, object body)
    {
        var response = await PostAsync(path, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> PostAsync(string path, object body) => BffHarness.PostJsonAsync(_client, path, body);

    private async Task<decimal> BalanceQuantityAsync(Guid warehouse, Guid product)
    {
        var balance = await _client.GetFromJsonAsync<JsonElement>(
            $"/api/inventory/balances?warehouseId={warehouse}&productId={product}",
            Ct);
        return StockPostingTests.Amount(balance.GetProperty("quantity"));
    }

    private async Task<long> CountAdjustmentsAsync(Guid product)
    {
        await using var owner = new NpgsqlConnection(postgres.MigrationsConnectionString);
        await owner.OpenAsync(Ct);
        return await TestDatabase.CountAsync(
            owner,
            $"SELECT count(*) FROM inventory.stock_movements WHERE tenant_id = '{_tenant.Value}' AND product_id = '{product}' AND kind = 'count_adjustment'",
            Ct);
    }
}
