using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// A return is goods only. A service is corrected with a price change. Goods come back into stock at the cost the
/// invoice issued them at, whatever the average cost or the price has become since.
/// </summary>
public sealed class GoodsReturnTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "sales-goods-return");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task A_service_cannot_be_returned_but_its_price_can_be_lowered()
    {
        var (invoice, line) = await PostedServiceInvoiceAsync();

        var refused = await CreditAsync(invoice, new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = line, quantity = "1" } } });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("sales.credit_not_goods", await SalesHarness.CodeOf(refused));

        var lowered = await CreditAsync(
            invoice,
            new { issueDate = "2026-11-28", kind = "price", lines = new[] { new { invoiceLineId = line, newUnitPrice = "15" } } });
        Assert.Equal(HttpStatusCode.Created, lowered.StatusCode);
        var posted = await _sales.PostAndReadAsync((await lowered.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid());
        Assert.Equal(5.00m, SalesHarness.Amount(posted.GetProperty("net")));
    }

    [Fact]
    public async Task A_return_draft_that_names_a_service_is_refused_at_posting()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 10m, 10.00m);
        var invoice = await _sales.DraftAsync(customer, warehouse, product, 3m, 20.00m);
        var line = LineId(await _sales.PostAndReadAsync(invoice));

        var created = await CreditAsync(invoice, new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = line, quantity = "1" } } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var note = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        // The API no longer makes such a draft; one saved before this rule can exist, so the row is written as the owner.
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct))
        {
            await using var update = new NpgsqlCommand("UPDATE sales.invoice_lines SET product_kind = 'service' WHERE invoice_id = @id", owner);
            update.Parameters.AddWithValue("id", note);
            Assert.Equal(1, await update.ExecuteNonQueryAsync(Ct));
        }

        var refused = await _sales.PostAsync(note);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("sales.credit_not_goods", await SalesHarness.CodeOf(refused));
    }

    [Fact]
    public async Task Returned_goods_come_back_at_the_invoice_cost_after_the_average_and_the_price_changed()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 10m, 10.00m);
        var invoice = await _sales.DraftAsync(customer, warehouse, product, 3m, 20.00m);
        var line = LineId(await _sales.PostAndReadAsync(invoice));
        await _sales.ReceiveAsync(warehouse, product, 10m, 11.50m);

        var lowered = await CreditAsync(
            invoice,
            new { issueDate = "2026-11-28", kind = "price", lines = new[] { new { invoiceLineId = line, newUnitPrice = "15" } } });
        await _sales.PostAndReadAsync((await lowered.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid());

        var created = await CreditAsync(invoice, new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = line, quantity = "2" } } });
        var returned = await _sales.PostAndReadAsync((await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid());

        // Two units at the invoice's 10.00, not at today's average of 10.88 and not at the sales price.
        Assert.Equal(20.00m, SalesHarness.Amount(returned.GetProperty("cost")));
        Assert.Equal(19m, await _sales.StockAsync(warehouse, product));
    }

    private static Guid LineId(JsonElement document) => document.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();

    private Task<HttpResponseMessage> CreditAsync(Guid invoice, object body) =>
        _sales.PostJsonAsync($"/api/sales/invoices/{invoice}/credit-notes", body);

    private async Task<(Guid Invoice, Guid Line)> PostedServiceInvoiceAsync()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var service = await _sales.CreateProductAsync("S-1", kind: "service");
        var invoice = await _sales.DraftAsync(customer, warehouse, service, 1m, 20.00m);
        return (invoice, LineId(await _sales.PostAndReadAsync(invoice)));
    }
}
