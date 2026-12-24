using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>A product's unit changes freely until stock or a posted document recorded a quantity of it (GH #938).</summary>
public sealed class ProductUnitChangeTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "unit-change");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task An_unused_product_and_a_drafted_one_change_their_unit()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync();
        var customer = await _sales.CreateCustomerAsync();
        await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m);

        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(product, "KGM")).StatusCode);
    }

    [Fact]
    public async Task A_draft_saved_in_the_old_unit_does_not_post_until_it_is_saved_again()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync();
        var customer = await _sales.CreateCustomerAsync();
        var draft = await _sales.DraftAsync(customer, warehouse, product, 2m, 20.00m);
        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(product, "KGM")).StatusCode);
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, product, 5m, 10.00m));

        var refused = await _sales.PostJsonAsync($"/api/sales/invoices/{draft}/post", new { });

        Assert.Equal("sales.line_unit_stale", await SalesHarness.CodeOf(refused));

        var saved = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{draft}", Ct);
        var again = await _sales.PutJsonAsync(
            $"/api/sales/invoices/{draft}",
            new
            {
                customerId = customer,
                issueDate = "2026-11-28",
                saleDate = (string?) null,
                warehouseId = warehouse,
                version = saved.GetProperty("version").GetInt32(),
                lines = new[] { new { productId = product, quantity = "2", unitPrice = "20.00", discountPercent = "0" } },
            });
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var posted = await _sales.PostAndReadAsync(draft);
        Assert.Equal("KGM", posted.GetProperty("lines").EnumerateArray().Single().GetProperty("unitCode").GetString());
    }

    [Fact]
    public async Task A_product_with_a_receipt_keeps_its_unit_and_saves_with_the_same_one()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, product, 1m, 10.00m));

        await AssertRefusedAsync(product);
        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(product, "C62")).StatusCode);
    }

    [Fact]
    public async Task A_service_on_a_posted_invoice_keeps_its_unit()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var service = await _sales.CreateProductAsync(kind: "service");
        var customer = await _sales.CreateCustomerAsync();
        var invoice = await _sales.DraftAsync(customer, warehouse, service, 1m, 20.00m);
        await _sales.TrackedAsync(() => _sales.PostAndReadAsync(invoice));

        await AssertRefusedAsync(service);
    }

    [Fact]
    public async Task A_draft_count_keeps_the_unit_until_its_line_is_removed()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync();
        var created = await _sales.PostJsonAsync(
            "/api/inventory/counts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = "2" } } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var count = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        await AssertRefusedAsync(product);

        var emptied = await _sales.PutJsonAsync($"/api/inventory/counts/{count}/lines", Array.Empty<object>());
        Assert.Equal(HttpStatusCode.OK, emptied.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(product, "KGM")).StatusCode);
    }

    [Fact]
    public async Task An_open_order_keeps_the_unit_until_it_is_deleted()
    {
        var product = await _sales.CreateProductAsync();
        var customer = await _sales.CreateCustomerAsync();
        var created = await _sales.PostJsonAsync(
            "/api/sales/orders",
            new
            {
                customerId = customer,
                orderDate = "2026-11-28",
                lines = new[] { new { productId = product, quantity = "2", unitPrice = "20.00", discountPercent = "0" } },
            });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var order = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        await AssertRefusedAsync(product);

        using var delete = new HttpRequestMessage(HttpMethod.Delete, $"/api/sales/orders/{order}");
        delete.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(_sales.Client));
        var deleted = await _sales.Client.SendAsync(delete, Ct);
        Assert.True(deleted.IsSuccessStatusCode, $"delete answered {(int) deleted.StatusCode}");
        Assert.Equal(HttpStatusCode.OK, (await SaveAsync(product, "KGM")).StatusCode);
    }

    [Fact]
    public async Task A_posted_count_with_no_difference_keeps_the_unit()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync();
        var created = await _sales.PostJsonAsync(
            "/api/inventory/counts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = "0" } } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var count = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await _sales.PostJsonAsync($"/api/inventory/counts/{count}/post", new { })).StatusCode);

        await AssertRefusedAsync(product);
    }

    private async Task AssertRefusedAsync(Guid product)
    {
        var refused = await SaveAsync(product, "KGM");

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("catalog.unit_in_use", await SalesHarness.CodeOf(refused));
    }

    private async Task<HttpResponseMessage> SaveAsync(Guid product, string unit)
    {
        var record = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/metadata/records/product/{product}", Ct);
        var data = record.GetProperty("data");
        return await _sales.PutJsonAsync(
            $"/api/metadata/records/product/{product}",
            new
            {
                version = record.GetProperty("version").GetInt32(),
                data = new Dictionary<string, object?>
                {
                    ["code"] = data.GetProperty("code").GetString(),
                    ["name"] = data.GetProperty("name").GetString(),
                    ["kind"] = data.GetProperty("kind").GetString(),
                    ["unit"] = unit,
                    ["vatRate"] = data.GetProperty("vatRate").GetString(),
                    ["isActive"] = true,
                },
            });
    }
}
