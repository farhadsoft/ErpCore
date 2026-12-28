using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// An id of another company is an id that does not exist (GH #32, item 5): a warehouse, price list, product, barcode or stock count
/// of company A answers 404 with its code to company B, as a route id and as a <c>productId</c> or <c>warehouseId</c> in a body, and
/// company A's rows stay as they were. The two lookups that answer a list (stock quantities, a barcode by its code) answer an empty one.
/// </summary>
public sealed class ForeignIdTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private const string Ean13 = "4006381333931";

    private HttpClient _owner = null!;

    private HttpClient _stranger = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _owner = (await host.OpenCompanyAsync("foreign-owner")).Browser;
        _stranger = (await host.OpenCompanyAsync("foreign-stranger")).Browser;
    }

    public ValueTask DisposeAsync()
    {
        _owner.Dispose();
        _stranger.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Another_companys_warehouse_is_404_as_a_route_id_and_as_a_posting_or_count_warehouse()
    {
        var foreign = await WarehouseAsync(_owner);
        var own = await WarehouseAsync(_stranger);
        var product = await ProductAsync(_stranger);

        await AssertNotFoundAsync(
            await BffHarness.PutJsonAsync(_stranger, $"/api/inventory/warehouses/{foreign}", new { code = "STOLEN", name = "Stolen", isActive = false }),
            "inventory.not_found");
        await AssertNotFoundAsync(
            await BffHarness.PostJsonAsync(_stranger, "/api/inventory/receipts", Receipt(foreign, product)),
            "inventory.warehouse_not_found");
        await AssertNotFoundAsync(
            await BffHarness.PostJsonAsync(
                _stranger,
                "/api/inventory/transfers",
                new { warehouseId = own, targetWarehouseId = foreign, lines = new[] { new { productId = product, quantity = "1" } } }),
            "inventory.warehouse_not_found");
        await AssertNotFoundAsync(
            await BffHarness.PostJsonAsync(_stranger, "/api/inventory/counts", Count(foreign, product)),
            "inventory.warehouse_not_found");

        var warehouses = await _owner.GetFromJsonAsync<JsonElement>("/api/inventory/warehouses", Ct);
        var kept = warehouses.EnumerateArray().Single(warehouse => warehouse.GetProperty("id").GetGuid() == foreign);
        Assert.Equal("Main", kept.GetProperty("name").GetString());
        Assert.True(kept.GetProperty("isActive").GetBoolean());
        await AssertNoMovementsAsync(foreign);
    }

    /// <summary>ERPCO-783: saving a count refuses a warehouse in the words of a posting, at its box, without the internal number.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_new_count_refuses_a_warehouse_it_cannot_use_at_its_box_and_without_the_number(bool foreign)
    {
        var warehouse = await WarehouseAsync(foreign ? _owner : _stranger);
        if (!foreign)
        {
            var off = await BffHarness.PutJsonAsync(
                _stranger, $"/api/inventory/warehouses/{warehouse}", new { code = "OFF-783", name = "Closed", isActive = false });
            Assert.True(off.IsSuccessStatusCode, await off.Content.ReadAsStringAsync(Ct));
        }

        using var problem = await AssertNotFoundAsync(
            await BffHarness.PostJsonAsync(_stranger, "/api/inventory/counts", Count(warehouse, await ProductAsync(_stranger))),
            "inventory.warehouse_not_found");

        var body = problem.RootElement.ToString();
        Assert.True(problem.RootElement.TryGetProperty("errors", out var errors) && errors.TryGetProperty("/warehouseId", out _), body);
        Assert.Equal(
            "This warehouse was not found or is switched off. Choose another.",
            Assert.Single(errors.GetProperty("/warehouseId").EnumerateArray()).GetString());
        Assert.DoesNotContain(warehouse.ToString(), body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Another_companys_product_is_404_product_not_found_in_a_posting_and_in_a_count()
    {
        var foreign = await ProductAsync(_owner);
        var warehouse = await WarehouseAsync(_stranger);

        await AssertNotFoundAsync(
            await BffHarness.PostJsonAsync(_stranger, "/api/inventory/receipts", Receipt(warehouse, foreign)),
            "inventory.product_not_found");
        var count = await BffHarness.PostJsonAsync(_stranger, "/api/inventory/counts", Count(warehouse, foreign));
        using var problem = await AssertNotFoundAsync(count, "inventory.product_not_found");
        Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("/lines/0/productId", out _), problem.RootElement.ToString());

        await AssertNoMovementsAsync(warehouse);
    }

    [Fact]
    public async Task Another_companys_stock_count_is_404_to_a_line_change_and_to_posting()
    {
        var warehouse = await WarehouseAsync(_owner);
        var product = await ProductAsync(_owner);
        var count = await CreatedAsync(_owner, "/api/inventory/counts", Count(warehouse, product));
        var strangersProduct = await ProductAsync(_stranger);

        await AssertNotFoundAsync(
            await BffHarness.PutJsonAsync(
                _stranger,
                $"/api/inventory/counts/{count}/lines",
                new[] { new { productId = strangersProduct, countedQuantity = "99" } }),
            "inventory.not_found");
        await AssertNotFoundAsync(
            await BffHarness.PostJsonAsync(_stranger, $"/api/inventory/counts/{count}/post", new { }),
            "inventory.not_found");

        var kept = await _owner.GetFromJsonAsync<JsonElement>($"/api/inventory/counts/{count}", Ct);
        Assert.Equal("draft", kept.GetProperty("status").GetString());
        var line = Assert.Single(kept.GetProperty("lines").EnumerateArray());
        Assert.Equal(product, line.GetProperty("productId").GetGuid());
        Assert.Equal(3m, StockPostingTests.Amount(line.GetProperty("countedQuantity")));
    }

    [Fact]
    public async Task Another_companys_price_list_is_404_and_its_product_is_product_not_found_in_a_price()
    {
        var foreignList = await CreatedAsync(_owner, "/api/catalog/price-lists", new { name = "Retail", isDefault = false });
        var foreignProduct = await ProductAsync(_owner);
        var ownList = await CreatedAsync(_stranger, "/api/catalog/price-lists", new { name = "Retail", isDefault = false });
        var ownProduct = await ProductAsync(_stranger);

        await AssertNotFoundAsync(
            await BffHarness.PutJsonAsync(_stranger, $"/api/catalog/price-lists/{foreignList}/items", Price(ownProduct)),
            "catalog.not_found");

        var price = await BffHarness.PutJsonAsync(_stranger, $"/api/catalog/price-lists/{ownList}/items", Price(foreignProduct));
        var body = await price.Content.ReadAsStringAsync(Ct);
        Assert.True(price.StatusCode == HttpStatusCode.BadRequest, $"{(int)price.StatusCode} {body}");
        using var problem = JsonDocument.Parse(body);
        Assert.Equal("catalog.product_not_found", problem.RootElement.GetProperty("code").GetString());
        Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("/productId", out _), body);

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(
            0,
            await TestDatabase.CountAsync(
                owner,
                $"SELECT count(*) FROM catalog.price_list_items WHERE price_list_id IN ('{foreignList}', '{ownList}')",
                Ct));
    }

    [Fact]
    public async Task Another_companys_product_is_404_to_adding_a_barcode_and_its_barcode_is_404_to_removal()
    {
        var foreign = await ProductAsync(_owner);
        var barcode = await CreatedAsync(_owner, $"/api/catalog/products/{foreign}/barcodes", new { code = Ean13, kind = "ean13" });

        await AssertNotFoundAsync(
            await BffHarness.PostJsonAsync(_stranger, $"/api/catalog/products/{foreign}/barcodes", new { code = "96385074", kind = "ean8" }),
            "catalog.not_found");
        await AssertNotFoundAsync(
            await DeleteAsync(_stranger, $"/api/catalog/products/{foreign}/barcodes/{barcode}"),
            "catalog.not_found");

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(
            [Ean13],
            await TestDatabase.StringsAsync(owner, $"SELECT code FROM catalog.product_barcodes WHERE product_id = '{foreign}'", Ct));
    }

    [Fact]
    public async Task Another_companys_product_and_warehouse_give_no_stock_row()
    {
        var warehouse = await WarehouseAsync(_owner);
        var product = await ProductAsync(_owner);
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.PostJsonAsync(_owner, "/api/inventory/receipts", Receipt(warehouse, product))).StatusCode);

        foreach (var path in new[] { $"/api/inventory/stock?productId={product}", $"/api/inventory/stock?productId={product}&warehouseId={warehouse}" })
        {
            var strangers = await _stranger.GetFromJsonAsync<JsonElement>(path, Ct);
            Assert.True(strangers.GetArrayLength() == 0, $"{path} shows another company {strangers}");
            var own = Assert.Single((await _owner.GetFromJsonAsync<JsonElement>(path, Ct)).EnumerateArray());
            Assert.Equal(product, own.GetProperty("productId").GetGuid());
            Assert.Equal(warehouse, own.GetProperty("warehouseId").GetGuid());
        }
    }

    [Fact]
    public async Task Another_companys_barcode_is_not_found_by_its_code()
    {
        const string Code = "OWNER-571";
        var product = await ProductAsync(_owner);
        await CreatedAsync(_owner, $"/api/catalog/products/{product}/barcodes", new { code = Code, kind = "code128" });

        var strangers = await _stranger.GetFromJsonAsync<JsonElement>($"/api/catalog/barcodes?code={Code}", Ct);
        Assert.True(strangers.GetArrayLength() == 0, $"the barcode shows another company {strangers}");
        var own = Assert.Single((await _owner.GetFromJsonAsync<JsonElement>($"/api/catalog/barcodes?code={Code}", Ct)).EnumerateArray());
        Assert.Equal(product, own.GetProperty("productId").GetGuid());
    }

    private static async Task<HttpResponseMessage> DeleteAsync(HttpClient client, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, path);
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(client));
        return await client.SendAsync(request, Ct);
    }

    private async Task AssertNoMovementsAsync(Guid warehouse)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(
            0,
            await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM inventory.stock_movements WHERE warehouse_id = '{warehouse}'", Ct));
    }

    private static async Task<JsonDocument> AssertNotFoundAsync(HttpResponseMessage response, string code)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{response.RequestMessage?.RequestUri}: {(int)response.StatusCode} {body}");
        var problem = JsonDocument.Parse(body);
        Assert.Equal(code, problem.RootElement.GetProperty("code").GetString());
        return problem;
    }

    private static object Receipt(Guid warehouse, Guid product) =>
        new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "1", unitCost = "10" } } };

    private static object Count(Guid warehouse, Guid product) =>
        new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = "3" } } };

    private static object Price(Guid product) => new { productId = product, unitPrice = "10", validFrom = "2026-01-01" };

    private static Task<Guid> WarehouseAsync(HttpClient client) =>
        CreatedAsync(client, "/api/inventory/warehouses", new { code = $"W{Guid.NewGuid():N}"[..9], name = "Main", isActive = true });

    private static Task<Guid> ProductAsync(HttpClient client) =>
        CreatedAsync(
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

    private static async Task<Guid> CreatedAsync(HttpClient client, string path, object body)
    {
        var response = await BffHarness.PostJsonAsync(client, path, body);
        Assert.True(
            response.StatusCode == HttpStatusCode.Created,
            $"{path} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }
}
