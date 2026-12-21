using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// Every amount and quantity on the sales wire is a decimal string; a JSON number is refused instead of being accepted at whatever
/// precision the serializer happened to use.
/// </summary>
public sealed class SalesWireTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "sales-wire");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task Every_amount_on_an_invoice_response_is_a_decimal_string()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 10m, 10.00m);

        var invoice = await _sales.DraftAsync(customer, warehouse, product, 3m, 20.00m);
        var draft = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{invoice}", Ct);

        foreach (var name in new[] { "net", "vat", "gross", "cost" })
        {
            Assert.Equal(JsonValueKind.String, draft.GetProperty(name).ValueKind);
        }

        var line = draft.GetProperty("lines").EnumerateArray().Single();
        foreach (var name in new[] { "quantity", "unitPrice", "discountPercent", "vatPercent", "net", "vat", "gross" })
        {
            Assert.Equal(JsonValueKind.String, line.GetProperty(name).ValueKind);
        }

        Assert.Equal(60.00m, SalesHarness.Amount(draft.GetProperty("net")));
        Assert.Equal(13.80m, SalesHarness.Amount(draft.GetProperty("vat")));
    }

    [Fact]
    public async Task A_json_number_in_a_money_field_is_refused()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();

        // 20.00 as a JSON number, not as "20.00": the request is refused rather than silently accepted.
        var response = await _sales.Handler.PostJsonAsync(
            "/api/sales/invoices",
            new
            {
                customerId = customer,
                issueDate = "2026-11-28",
                warehouseId = warehouse,
                lines = new[] { new { productId = product, quantity = 1, unitPrice = 20.00 } },
            });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("sales.amount_format", await SalesHarness.CodeOf(response));
    }
}
