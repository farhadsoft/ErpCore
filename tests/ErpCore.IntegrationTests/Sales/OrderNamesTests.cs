using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// An order answers with what a reader needs to see it: the customer's name, and each line's product name and unit, as an invoice does.
/// Without them the opened order showed an empty customer, product codes and no unit.
/// </summary>
public sealed class OrderNamesTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new SalesHarness(postgres, "order-names");
        await _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task Every_answer_with_an_order_names_the_customer_the_products_and_the_units()
    {
        var customer = await _harness.CreateCustomerAsync("Acme Sp. z o.o.");
        var product = await _harness.CreateProductAsync();
        var input = new
        {
            customerId = customer,
            orderDate = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            lines = new[] { new { productId = product, quantity = "2", unitPrice = "100.00", discountPercent = "0" } },
        };

        var created = await ReadAsync(await _harness.PostJsonAsync("/api/sales/orders", input), HttpStatusCode.Created);
        var id = created.GetProperty("id").GetGuid();
        var opened = await ReadAsync(await _harness.Client.GetAsync(new Uri($"/api/sales/orders/{id}", UriKind.Relative), Ct), HttpStatusCode.OK);
        var saved = await ReadAsync(
            await _harness.PutJsonAsync(
                $"/api/sales/orders/{id}",
                new { input.customerId, input.orderDate, input.lines, version = opened.GetProperty("version").GetInt32() }),
            HttpStatusCode.OK);

        foreach (var order in new[] { created, opened, saved })
        {
            Assert.Equal("Acme Sp. z o.o.", order.GetProperty("customerName").GetString());
            var line = Assert.Single(order.GetProperty("lines").EnumerateArray());
            Assert.Equal("Widget", line.GetProperty("productName").GetString());
            Assert.False(string.IsNullOrEmpty(line.GetProperty("unitCode").GetString()));
        }
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }
}
