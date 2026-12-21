using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// ERPCO-312: a draft is checked when it is saved, not only when it is posted, so it names only this company's warehouse and products.
/// One case per draft that takes them: the sales order (since ERPCO-289), the invoice and the stock count, on create and on change. The
/// other company's ids come from a second company on the same host.
/// </summary>
public sealed class DraftReferenceTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _other = null!;

    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _other = new SalesHarness(postgres, "draft-ref-other");
        await _other.InitializeAsync();
        _sales = SalesHarness.OnHost(_other.Handler, "draft-ref");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _sales.DisposeAsync();
        await _other.DisposeAsync();
    }

    [Fact]
    public async Task An_order_names_a_warehouse_of_this_company()
    {
        var foreign = await _other.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();

        var response = await _sales.PostJsonAsync("/api/sales/orders", new
        {
            customerId = customer,
            orderDate = "2026-11-28",
            warehouseId = foreign,
            lines = new[] { new { productId = product, quantity = "1", unitPrice = "1.00", discountPercent = "0" } },
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("sales.warehouse_invalid", await SalesHarness.CodeOf(response));
    }

    [Fact]
    public async Task An_invoice_draft_names_a_warehouse_of_this_company_when_created_and_when_changed()
    {
        var foreign = await _other.CreateWarehouseAsync();
        var own = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();

        var created = await _sales.DraftInvoiceAsync(customer, foreign, product, 1m, 1.00m);
        Assert.Equal(HttpStatusCode.BadRequest, created.StatusCode);
        Assert.Equal("sales.warehouse_invalid", await SalesHarness.CodeOf(created));

        var invoice = await _sales.DraftAsync(customer, own, product, 1m, 1.00m);
        var version = (await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{invoice}", Ct)).GetProperty("version").GetInt32();
        var changed = await _sales.PutJsonAsync($"/api/sales/invoices/{invoice}", new
        {
            customerId = customer,
            issueDate = "2026-11-28",
            warehouseId = foreign,
            version,
            lines = new[] { new { productId = product, quantity = "1", unitPrice = "1.00", discountPercent = "0" } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, changed.StatusCode);
        Assert.Equal("sales.warehouse_invalid", await SalesHarness.CodeOf(changed));
    }

    [Fact]
    public async Task A_stock_count_names_products_of_this_company_when_created_and_when_changed()
    {
        var foreign = await _other.CreateProductAsync();
        var own = await _sales.CreateProductAsync();
        var warehouse = await _sales.CreateWarehouseAsync();

        var created = await _sales.PostJsonAsync(
            "/api/inventory/counts",
            new { warehouseId = warehouse, lines = new[] { new { productId = own, countedQuantity = "1" }, new { productId = foreign, countedQuantity = "1" } } });
        Assert.Equal(HttpStatusCode.NotFound, created.StatusCode);
        Assert.Equal("inventory.product_not_found", await SalesHarness.CodeOf(created));

        var draft = await _sales.PostJsonAsync(
            "/api/inventory/counts",
            new { warehouseId = warehouse, lines = new[] { new { productId = own, countedQuantity = "1" } } });
        Assert.Equal(HttpStatusCode.Created, draft.StatusCode);
        var count = (await draft.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        var changed = await _sales.PutJsonAsync(
            $"/api/inventory/counts/{count}/lines",
            new[] { new { productId = foreign, countedQuantity = "2" } });
        Assert.Equal(HttpStatusCode.NotFound, changed.StatusCode);
        Assert.Equal("inventory.product_not_found", await SalesHarness.CodeOf(changed));
    }
}
