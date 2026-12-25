using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>A changed order keeps the line rules a new one has: quantity above 0, price not below 0, discount 0 to 100.</summary>
public sealed class OrderLineRangeTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private Guid _customer;

    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "sales-order-range");
        await _sales.InitializeAsync();
        _customer = await _sales.CreateCustomerAsync();
        _product = await _sales.CreateProductAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Theory]
    [InlineData("0", "10.00", "0")]
    [InlineData("-1", "10.00", "0")]
    [InlineData("1", "-0.01", "0")]
    [InlineData("1", "10.00", "-0.01")]
    [InlineData("1", "10.00", "100.01")]
    public async Task A_line_out_of_range_is_refused_on_create_and_on_change(string quantity, string unitPrice, string discount)
    {
        await AssertRefusedAsync(await _sales.PostJsonAsync("/api/sales/orders", Order(quantity, unitPrice, discount)));

        var created = await _sales.PostJsonAsync("/api/sales/orders", Order("2", "10.00", "5"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var order = await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var path = $"/api/sales/orders/{order.GetProperty("id").GetGuid()}";
        var version = order.GetProperty("version").GetInt32();
        var before = await _sales.Client.GetStringAsync(path, Ct);

        await AssertRefusedAsync(await _sales.PutJsonAsync(path, Order(quantity, unitPrice, discount, version)));

        Assert.Equal(before, await _sales.Client.GetStringAsync(path, Ct));

        // The limits themselves are allowed.
        var changed = await _sales.PutJsonAsync(path, Order("1", "0", "100", version));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
    }

    private static async Task AssertRefusedAsync(HttpResponseMessage response) =>
        Assert.Equal((HttpStatusCode.BadRequest, "sales.lines_invalid"), (response.StatusCode, await SalesHarness.CodeOf(response)));

    private object Order(string quantity, string unitPrice, string discountPercent, int? version = null) => new
    {
        customerId = _customer,
        orderDate = "2026-11-28",
        version,
        lines = new[] { new { productId = _product, quantity, unitPrice, discountPercent } },
    };
}
