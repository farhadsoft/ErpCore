using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// A sale refuses what its columns cannot keep as typed, naming the line: a quantity finer than 4 decimals (ERPCO-971), and a
/// quantity, price, line or total too large, which answered 500 (ERPCO-992).
/// </summary>
public sealed class SaleAmountLimitTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;
    private Guid _warehouse;
    private Guid _customer;
    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "sales-amount-limits");
        await _sales.InitializeAsync();
        _warehouse = await _sales.CreateWarehouseAsync();
        _customer = await _sales.CreateCustomerAsync();
        _product = await _sales.CreateProductAsync("P-1", "service");
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Theory]
    [InlineData("1.00005", "1000000", "sales.lines_invalid", "/lines/1/quantity")]
    [InlineData("100000000000000", "100000", "sales.lines_invalid", "/lines/1/quantity")]
    [InlineData("79228162514264337593543950335", "2", "sales.lines_invalid", "/lines/1/quantity")]
    [InlineData("1", "9999999999999999", "sales.lines_invalid", "/lines/1/unitPrice")]
    [InlineData("1", "99999999999999.99995", "sales.lines_invalid", "/lines/1/unitPrice")]
    [InlineData("999999999999999", "999999999999999", "sales.lines_invalid", "/lines/1/quantity,/lines/1/unitPrice")]
    [InlineData("99999999999999", "99999999999999", "sales.amount_too_large", "/lines/1/quantity")]
    [InlineData("90000000", "100000000", "sales.amount_too_large", "/lines/1/quantity")]
    public async Task A_line_the_books_cannot_keep_is_refused_wherever_it_is_typed(
        string quantity, string unitPrice, string code, string pointers)
    {
        var order = await CreatedAsync("/api/sales/orders", Body(("2", "10"), ("1", "1")));
        var draft = await CreatedAsync("/api/sales/invoices", Body(("2", "10"), ("1", "1")));
        (string, string)[] wrong = [("1", "1"), (quantity, unitPrice)];

        await RefusedAsync(await _sales.PostJsonAsync("/api/sales/orders", Body(wrong)), code, pointers, "Line 2");
        await RefusedAsync(await _sales.PutJsonAsync(Path("orders", order), Body(order, wrong)), code, pointers, "Line 2");
        await RefusedAsync(await _sales.PostJsonAsync("/api/sales/invoices/preview", Body(wrong)), code, pointers, "Line 2");
        await RefusedAsync(await _sales.PostJsonAsync("/api/sales/invoices", Body(wrong)), code, pointers, "Line 2");
        await RefusedAsync(await _sales.PutJsonAsync(Path("invoices", draft), Body(draft, wrong)), code, pointers, "Line 2");
    }

    [Fact]
    public async Task A_total_the_books_cannot_keep_is_refused_though_every_line_fits()
    {
        var order = await CreatedAsync("/api/sales/orders", Body(("2", "10")));
        var draft = await CreatedAsync("/api/sales/invoices", Body(("2", "10")));
        (string, string)[] two = [("50000000", "100000000"), ("50000000", "100000000")];
        const string Code = "sales.amount_too_large";

        await RefusedAsync(await _sales.PostJsonAsync("/api/sales/orders", Body(two)), Code, "/lines", "total");
        await RefusedAsync(await _sales.PutJsonAsync(Path("orders", order), Body(order, two)), Code, "/lines", "total");
        await RefusedAsync(await _sales.PostJsonAsync("/api/sales/invoices/preview", Body(two)), Code, "/lines", "total");
        await RefusedAsync(await _sales.PostJsonAsync("/api/sales/invoices", Body(two)), Code, "/lines", "total");
        await RefusedAsync(await _sales.PutJsonAsync(Path("invoices", draft), Body(draft, two)), Code, "/lines", "total");
    }

    /// <summary>No VAT rate is known for 2010, so the order has no total; its lines before VAT must still fit.</summary>
    [Fact]
    public async Task An_order_dated_before_the_first_VAT_rate_is_still_held_to_the_limit()
    {
        object Dated(params (string Quantity, string Price)[] lines) => new
        {
            customerId = _customer,
            orderDate = "2010-12-31",
            warehouseId = _warehouse,
            lines = lines.Select(line => new { productId = _product, quantity = line.Quantity, unitPrice = line.Price, discountPercent = "0" }),
        };
        const string Code = "sales.amount_too_large";

        await CreatedAsync("/api/sales/orders", Dated(("1", "1"), ("2", "10")));
        await RefusedAsync(
            await _sales.PostJsonAsync("/api/sales/orders", Dated(("1", "1"), ("99999999999999", "99999999999999"))),
            Code, "/lines/1/quantity", "Line 2");
        await RefusedAsync(
            await _sales.PostJsonAsync("/api/sales/orders", Dated(("60000000", "100000000"), ("60000000", "100000000"))),
            Code, "/lines", "total");
    }

    [Fact]
    public async Task An_old_order_the_books_cannot_value_still_lists_opens_and_shows_its_advances()
    {
        var sound = await CreatedAsync("/api/sales/orders", Body(("2", "10")));
        var old = await CreatedAsync("/api/sales/orders", Body([.. Enumerable.Repeat(("1", "1"), 10)]));
        var id = old.GetProperty("id").GetGuid();

        // What could be saved before the limit: written past the API, which now refuses it.
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct))
        {
            await using var update = new NpgsqlCommand(
                "UPDATE sales.order_lines SET quantity = 99999999999999.9999, unit_price = 99999999999999.9999 WHERE order_id = @id",
                owner);
            update.Parameters.AddWithValue("id", id);
            Assert.Equal(10, await update.ExecuteNonQueryAsync(Ct));
        }

        var list = (await ReadAsync("/api/sales/orders")).EnumerateArray()
            .ToDictionary(order => order.GetProperty("id").GetGuid());
        Assert.False(list[id].TryGetProperty("paid", out _));
        Assert.Equal(24.60m, SalesHarness.Amount(list[sound.GetProperty("id").GetGuid()].GetProperty("paid").GetProperty("total")));

        var read = await ReadAsync($"/api/sales/orders/{id}");
        Assert.False(read.TryGetProperty("paid", out _));
        Assert.Equal(10, read.GetProperty("lines").GetArrayLength());

        // A VAT payer takes no money in advance whatever the order is worth, so only another company shows that the order's value is not read.
        var status = await _sales.PostJsonAsync("/api/sales/vat-statuses", new { effectiveFrom = "2026-01-01", isVatPayer = false });
        Assert.Equal(HttpStatusCode.Created, status.StatusCode);
        var advances = await ReadAsync($"/api/payments/orders/{id}/advances");
        Assert.Equal(0m, SalesHarness.Amount(advances.GetProperty("canTake")));
    }

    [Fact]
    public async Task The_finest_and_large_values_the_books_keep_are_saved_as_typed()
    {
        var draft = await CreatedAsync("/api/sales/invoices", Body(("1.00000", "1000000"), ("1000000.0001", "1000000")));

        Assert.Equal(
            [1m, 1000000.0001m],
            draft.GetProperty("lines").EnumerateArray().Select(line => SalesHarness.Amount(line.GetProperty("quantity"))));
    }

    [Fact]
    public async Task A_sale_from_an_order_and_a_return_refuse_a_quantity_finer_than_four_decimals()
    {
        var order = await CreatedAsync("/api/sales/orders", Body(("2", "10")));
        var orderLine = order.GetProperty("lines")[0].GetProperty("id").GetGuid();
        await RefusedAsync(
            await _sales.PostJsonAsync(
                $"{Path("orders", order)}/invoice",
                new { issueDate = _sales.Today, warehouseId = _warehouse, lines = new[] { new { orderLineId = orderLine, quantity = "1.00005" } } }),
            "sales.lines_invalid", "/lines/0/quantity", "Line 1");

        var goods = await _sales.CreateProductAsync("P-2");
        await _sales.ReceiveAsync(_warehouse, goods, 10m, 1.00m);
        var sale = await CreatedAsync("/api/sales/invoices", new
        {
            customerId = _customer,
            issueDate = "2026-11-28",
            warehouseId = _warehouse,
            lines = new[] { new { productId = goods, quantity = "3", unitPrice = "10", discountPercent = "0" } },
        });
        var id = sale.GetProperty("id").GetGuid();
        var sold = (await _sales.PostAndReadAsync(id)).GetProperty("lines")[0].GetProperty("id").GetGuid();

        await RefusedAsync(
            await _sales.PostJsonAsync(
                $"/api/sales/invoices/{id}/credit-notes",
                new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = sold, quantity = "1.00005" } } }),
            "sales.lines_invalid", "/lines/0/quantity", "Line 1");
    }

    private async Task<JsonElement> ReadAsync(string path)
    {
        var response = await _sales.Client.GetAsync(path, Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static string Path(string kind, JsonElement document) => $"/api/sales/{kind}/{document.GetProperty("id").GetGuid()}";

    private object Body(params (string Quantity, string Price)[] lines) => Body(null, lines);

    private object Body(JsonElement? stored, params (string Quantity, string Price)[] lines) => new
    {
        customerId = _customer,
        orderDate = "2026-11-28",
        issueDate = "2026-11-28",
        warehouseId = _warehouse,
        version = stored?.GetProperty("version").GetInt32(),
        lines = lines.Select(line => new { productId = _product, quantity = line.Quantity, unitPrice = line.Price, discountPercent = "0" }),
    };

    private async Task<JsonElement> CreatedAsync(string path, object body)
    {
        var response = await _sales.PostJsonAsync(path, body);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    /// <summary>400 with this code, pointing at exactly these fields, and saying where (decision 174).</summary>
    private static async Task RefusedAsync(HttpResponseMessage response, string code, string pointers, string where)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{(int)response.StatusCode} {text}");
        var problem = JsonDocument.Parse(text).RootElement;
        Assert.Equal(code, problem.GetProperty("code").GetString());
        Assert.Equal(
            pointers.Split(','),
            problem.GetProperty("errors").EnumerateObject().Select(error => error.Name).Order(StringComparer.Ordinal));
        Assert.Contains(where, problem.GetProperty("title").GetString());
    }
}
