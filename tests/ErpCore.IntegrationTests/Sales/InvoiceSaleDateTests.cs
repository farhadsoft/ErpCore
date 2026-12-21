using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Modules.Sales.Contracts;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>A sale date is free on a Polish invoice: omitted it follows the issue date, an explicit one is kept, posting fixes it.</summary>
public sealed class InvoiceSaleDateTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "sales-date");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task Without_a_sale_date_it_follows_the_issue_date_and_posting_keeps_it()
    {
        var (customer, warehouse, product) = await SetUpAsync();

        var invoice = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m, "2026-11-28");
        var draft = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{invoice}", Ct);
        Assert.Equal("2026-11-28", draft.GetProperty("saleDate").GetString());

        var changed = await _sales.Handler.PutJsonAsync(
            $"/api/sales/invoices/{invoice}",
            new
            {
                customerId = customer,
                issueDate = "2026-11-28",
                saleDate = "2026-11-20",
                warehouseId = warehouse,
                version = draft.GetProperty("version").GetInt32(),
                lines = new[] { new { productId = product, quantity = "1", unitPrice = "20.00", discountPercent = "0" } },
            });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal("2026-11-20", (await changed.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("saleDate").GetString());

        var posted = await _sales.PostAndReadAsync(invoice);
        Assert.Equal("2026-11-20", posted.GetProperty("saleDate").GetString());
    }

    [Fact]
    public async Task A_posted_invoice_refuses_a_new_sale_date()
    {
        var (customer, warehouse, product) = await SetUpAsync();
        var invoice = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m);
        await _sales.PostAndReadAsync(invoice);

        var changed = await _sales.Handler.PutJsonAsync(
            $"/api/sales/invoices/{invoice}",
            new
            {
                customerId = customer,
                issueDate = "2026-11-28",
                saleDate = "2026-11-20",
                warehouseId = warehouse,
                lines = new[] { new { productId = product, quantity = "1", unitPrice = "20.00", discountPercent = "0" } },
            });

        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        Assert.Equal("sales.invoice_posted", await SalesHarness.CodeOf(changed));
    }

    private async Task<(Guid Customer, Guid Warehouse, Guid Product)> SetUpAsync()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 10m, 10.00m);
        return (customer, warehouse, product);
    }
}
