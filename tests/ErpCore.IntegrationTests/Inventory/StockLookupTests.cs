using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// The two reads of the stock screen (GH #893): the quantity on hand of a list of products, <c>GET /api/inventory/stock</c>, and the
/// product behind a whole barcode, <c>GET /api/catalog/barcodes</c>; and the goods of a stock count (ERPCO-1138),
/// <c>GET /api/inventory/stock/goods</c>. The company is shared by the class: every Fact makes its own
/// products and warehouses and asks only for them, and the one that allows negative stock takes nothing away from the others.
/// </summary>
public sealed class StockLookupTests(PostgresFixture postgres, PermissionMatrixTests.SharedHost host)
    : IAsyncLifetime, IClassFixture<PermissionMatrixTests.SharedHost>, IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient Admin => host.Harness.Client;

    public async ValueTask InitializeAsync() => await host.EnsureStartedAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Every_role_that_reads_stock_gets_the_quantity_and_no_cost()
    {
        var warehouse = await WarehouseAsync();
        var product = await ProductAsync();
        await PostAsync("receipts", warehouse, product, "3", "7.3137");

        foreach (var (who, browser) in new[]
        {
            ("Admin", Admin),
            ("Sales", host.StarterMembers["Sales"].Browser),
            ("Warehouse", host.StarterMembers["Warehouse"].Browser),
        })
        {
            var row = Assert.Single(await StockAsync(browser, null, product));
            var fields = string.Join(",", row.EnumerateObject().Select(field => field.Name));
            Assert.True(fields == "productId,warehouseId,quantity", $"{who} gets the fields {fields}");
            Assert.Equal((product, warehouse, 3m), Row(row));
        }
    }

    [Fact]
    public async Task A_hundred_products_are_answered_and_a_repeated_id_counts_once()
    {
        var warehouse = await WarehouseAsync();
        var product = await ProductAsync();
        await PostAsync("receipts", warehouse, product, "4", "1");
        Guid[] hundred = [product, .. Enumerable.Range(0, 99).Select(_ => Guid.CreateVersion7())];

        Assert.Equal((product, warehouse, 4m), Row(Assert.Single(await StockAsync(Admin, null, hundred))));
        Assert.Equal((product, warehouse, 4m), Row(Assert.Single(await StockAsync(Admin, null, [.. hundred, product]))));
    }

    [Fact]
    public async Task More_than_a_hundred_products_are_refused() =>
        await AssertRefusedAsync(
            StockPath(null, [.. Enumerable.Range(0, 101).Select(_ => Guid.CreateVersion7())]),
            "inventory.stock_too_many_products");

    [Fact]
    public async Task No_product_is_refused_so_the_whole_stock_is_never_listed()
    {
        await AssertRefusedAsync("/api/inventory/stock", "inventory.stock_products_required");
        await AssertRefusedAsync($"/api/inventory/stock?warehouseId={Guid.CreateVersion7()}", "inventory.stock_products_required");
    }

    [Fact]
    public async Task Each_product_has_its_quantity_per_warehouse_and_a_warehouse_keeps_only_its_own()
    {
        var (main, shop) = (await WarehouseAsync(), await WarehouseAsync());
        var (cable, plug) = (await ProductAsync(), await ProductAsync());
        await PostAsync("receipts", main, cable, "10", "2");
        await PostAsync("receipts", shop, cable, "2.5", "2");
        await PostAsync("receipts", main, plug, "7", "2");
        await PostAsync("receipts", shop, plug, "1", "2");

        (Guid, Guid, decimal)[] all = [(cable, main, 10m), (cable, shop, 2.5m), (plug, main, 7m), (plug, shop, 1m)];
        Assert.Equal(Sorted(all), (await StockAsync(Admin, null, plug, cable)).Select(Row));
        Assert.Equal(Sorted([(cable, shop, 2.5m), (plug, shop, 1m)]), (await StockAsync(Admin, shop, plug, cable)).Select(Row));
    }

    /// <summary>ERPCO-1138: more than the hundred products one page of the old reads took, in one answer.</summary>
    [Fact]
    public async Task The_goods_of_a_warehouse_are_all_that_lies_there_with_names_and_no_cost()
    {
        var (main, shop) = (await WarehouseAsync(), await WarehouseAsync());
        var (gone, elsewhere, never) = (await ProductAsync(), await ProductAsync(), await ProductAsync());
        var held = new List<Guid>();
        for (var index = 0; index < 101; index++)
        {
            held.Add(await ProductAsync());
        }

        await PostedAsync("/api/inventory/receipts", new
        {
            warehouseId = main,
            lines = held.Append(gone).Select(product => new { productId = product, quantity = "2.5", unitCost = "7.3137" }).ToArray(),
        });
        await PostAsync("receipts", shop, elsewhere, "4", "1");
        await PostAsync("issues", main, gone, "2.5");
        var code = await SwitchOffAsync(held[0]);

        var rows = await ListAsync(Admin, $"/api/inventory/stock/goods?warehouseId={main}");

        Assert.Equal(held.Order(), rows.Select(row => row.GetProperty("productId").GetGuid()).Order());
        Assert.DoesNotContain(never, rows.Select(row => row.GetProperty("productId").GetGuid()));
        var off = Assert.Single(rows, row => row.GetProperty("productId").GetGuid() == held[0]);
        Assert.Equal(["productId", "code", "name", "unit", "quantity"], off.EnumerateObject().Select(field => field.Name));
        Assert.Equal(
            (code, "Widget", "C62", "2.5"),
            (off.GetProperty("code").GetString(), off.GetProperty("name").GetString(), off.GetProperty("unit").GetString(),
                off.GetProperty("quantity").GetString()!.TrimEnd('0')));
    }

    [Fact]
    public async Task A_product_issued_down_to_nothing_has_no_row()
    {
        var warehouse = await WarehouseAsync();
        var product = await ProductAsync();
        await PostAsync("receipts", warehouse, product, "2", "5");
        Assert.Single(await StockAsync(Admin, null, product));

        await PostAsync("issues", warehouse, product, "2");

        Assert.Empty(await StockAsync(Admin, null, product));
    }

    [Fact]
    public async Task A_negative_quantity_is_shown()
    {
        var allowed = await BffHarness.PutJsonAsync(Admin, "/api/inventory/settings", new { allowNegativeStock = true });
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        var warehouse = await WarehouseAsync();
        var product = await ProductAsync();
        await PostAsync("receipts", warehouse, product, "1", "5");
        await PostAsync("issues", warehouse, product, "3");

        Assert.Equal((product, warehouse, -2m), Row(Assert.Single(await StockAsync(Admin, null, product))));
    }

    [Fact]
    public async Task A_whole_barcode_finds_its_product_until_it_is_removed()
    {
        const string Code = "Shelf-571-Ab";
        var product = await ProductAsync();
        var barcode = await CreatedAsync($"/api/catalog/products/{product}/barcodes", new { code = Code, kind = "code128" });

        foreach (var asked in new[] { Code, $"  {Code} " })
        {
            var hit = Assert.Single(await BarcodesAsync(asked));
            Assert.Equal(barcode, hit.GetProperty("id").GetGuid());
            Assert.Equal(product, hit.GetProperty("productId").GetGuid());
            Assert.Equal(Code, hit.GetProperty("code").GetString());
            Assert.Equal("code128", hit.GetProperty("kind").GetString());
        }

        foreach (var other in new[] { "Shelf-571", "571-Ab", "SHELF-571-AB", "shelf-571-ab", new string('9', 65), "Shelf\0" })
        {
            var hits = await BarcodesAsync(other);
            Assert.True(hits.Count == 0, $"'{other}' finds {Code}");
        }

        using var removal = new HttpRequestMessage(HttpMethod.Delete, $"/api/catalog/products/{product}/barcodes/{barcode}");
        removal.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(Admin));
        Assert.Equal(HttpStatusCode.NoContent, (await Admin.SendAsync(removal, Ct)).StatusCode);
        Assert.Empty(await BarcodesAsync(Code));
    }

    [Theory]
    [InlineData("/api/catalog/barcodes")]
    [InlineData("/api/catalog/barcodes?code=")]
    [InlineData("/api/catalog/barcodes?code=%20%20")]
    public async Task An_empty_barcode_is_refused(string path) => await AssertRefusedAsync(path, "catalog.barcode_required");

    /// <summary>The quantity is a decimal string on the wire; <c>GetString</c> refuses a JSON number.</summary>
    private static (Guid Product, Guid Warehouse, decimal Quantity) Row(JsonElement row) =>
        (
            row.GetProperty("productId").GetGuid(),
            row.GetProperty("warehouseId").GetGuid(),
            decimal.Parse(row.GetProperty("quantity").GetString()!, CultureInfo.InvariantCulture));

    /// <summary>By product id, then warehouse id, as PostgreSQL orders a uuid: by its text.</summary>
    private static IEnumerable<(Guid Product, Guid Warehouse, decimal Quantity)> Sorted((Guid Product, Guid Warehouse, decimal Quantity)[] rows) =>
        rows.OrderBy(row => row.Product.ToString(), StringComparer.Ordinal)
            .ThenBy(row => row.Warehouse.ToString(), StringComparer.Ordinal);

    private static string StockPath(Guid? warehouse, Guid[] products) =>
        $"/api/inventory/stock?{string.Join('&', products.Select(product => $"productId={product}"))}{(warehouse is null ? "" : $"&warehouseId={warehouse}")}";

    private static Task<List<JsonElement>> StockAsync(HttpClient browser, Guid? warehouse, params Guid[] products) =>
        ListAsync(browser, StockPath(warehouse, products));

    private Task<List<JsonElement>> BarcodesAsync(string code) =>
        ListAsync(Admin, $"/api/catalog/barcodes?code={Uri.EscapeDataString(code)}");

    private static async Task<List<JsonElement>> ListAsync(HttpClient browser, string path)
    {
        using var response = await browser.GetAsync(path, Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path}: {(int)response.StatusCode} {body}");
        return [.. JsonSerializer.Deserialize<JsonElement>(body).EnumerateArray()];
    }

    private async Task AssertRefusedAsync(string path, string code)
    {
        using var response = await Admin.GetAsync(path, Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"expected 400 {code}, got {(int)response.StatusCode} {body}");
        Assert.Equal(code, JsonSerializer.Deserialize<JsonElement>(body).GetProperty("code").GetString());
    }

    private async Task PostAsync(string kind, Guid warehouse, Guid product, string quantity, string? unitCost = null) =>
        await PostedAsync($"/api/inventory/{kind}", new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity, unitCost } } });

    /// <summary>Switches the product off and gives its code.</summary>
    private async Task<string> SwitchOffAsync(Guid product)
    {
        var path = $"/api/metadata/records/product/{product}";
        var record = await Admin.GetFromJsonAsync<JsonElement>(path, Ct);
        var data = record.GetProperty("data").Deserialize<Dictionary<string, object?>>()!;
        data["isActive"] = false;
        using var saved = await BffHarness.PutJsonAsync(Admin, path, new { version = record.GetProperty("version").GetInt64(), data });
        Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync(Ct));
        return record.GetProperty("data").GetProperty("code").GetString()!;
    }

    private Task<Guid> WarehouseAsync()
    {
        var code = $"W{Guid.NewGuid():N}"[..12];
        return CreatedAsync("/api/inventory/warehouses", new { code, name = code, isActive = true });
    }

    private Task<Guid> ProductAsync()
    {
        var data = new Dictionary<string, object?>
        {
            ["code"] = $"P{Guid.NewGuid():N}"[..12],
            ["name"] = "Widget",
            ["kind"] = "goods",
            ["unit"] = "C62",
            ["vatRate"] = "23",
            ["isActive"] = true,
        };
        return CreatedAsync("/api/metadata/records/product", new { data });
    }

    private async Task<Guid> CreatedAsync(string path, object body) => (await PostedAsync(path, body)).GetProperty("id").GetGuid();

    private async Task<JsonElement> PostedAsync(string path, object body)
    {
        using var response = await BffHarness.PostJsonAsync(Admin, path, body);
        Assert.True(
            response.StatusCode == HttpStatusCode.Created,
            $"{path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }
}
