using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;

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
    [InlineData("0", "10.00", "0", "quantity")]
    [InlineData("-1", "10.00", "0", "quantity")]
    [InlineData("1", "-0.01", "0", "unitPrice")]
    [InlineData("1", "10.00", "-0.01", "discountPercent")]
    [InlineData("1", "10.00", "100.01", "discountPercent")]
    public async Task A_line_out_of_range_is_refused_on_create_and_on_change(
        string quantity, string unitPrice, string discount, string field)
    {
        await AssertRefusedAsync(await _sales.PostJsonAsync("/api/sales/orders", Order(quantity, unitPrice, discount)), field);

        var created = await _sales.PostJsonAsync("/api/sales/orders", Order("2", "10.00", "5"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var order = await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var path = $"/api/sales/orders/{order.GetProperty("id").GetGuid()}";
        var version = order.GetProperty("version").GetInt32();
        var before = await _sales.Client.GetStringAsync(path, Ct);

        await AssertRefusedAsync(await _sales.PutJsonAsync(path, Order(quantity, unitPrice, discount, version)), field);

        Assert.Equal(before, await _sales.Client.GetStringAsync(path, Ct));

        // The limits themselves are allowed.
        var changed = await _sales.PutJsonAsync(path, Order("1", "0", "100", version));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
    }

    [Fact]
    public async Task Every_wrong_line_is_named_at_once_on_create_and_on_change()
    {
        var retired = await _sales.CreateProductAsync("P-2");
        var created = await _sales.PostJsonAsync("/api/sales/orders", Order("2", "10.00", "5"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var order = await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var path = $"/api/sales/orders/{order.GetProperty("id").GetGuid()}";
        var version = order.GetProperty("version").GetInt32();
        var before = await _sales.Client.GetStringAsync(path, Ct);
        var marked = await _sales.PostJsonAsync($"/api/catalog/products/{retired}/mark-for-deletion", new { });
        Assert.Equal(HttpStatusCode.NoContent, marked.StatusCode);

        object Lines(int? stored, params (Guid Product, string Quantity, string Price, string Discount)[] lines) => new
        {
            customerId = _customer,
            orderDate = "2026-11-28",
            version = stored,
            lines = lines.Select(line => new
            {
                productId = line.Product,
                quantity = line.Quantity,
                unitPrice = line.Price,
                discountPercent = line.Discount,
            }),
        };

        (Guid, string, string, string)[] wrong =
            [(_product, "0", "1.00", "101"), (_product, "1", "1.00", "0"), (retired, "1", "-1", "0")];
        string[] everyField =
            ["/lines/0/discountPercent", "/lines/0/quantity", "/lines/2/productId", "/lines/2/unitPrice"];

        await AssertNamedAsync(await _sales.PostJsonAsync("/api/sales/orders", Lines(null, wrong)), "sales.lines_invalid", everyField);
        await AssertNamedAsync(await _sales.PutJsonAsync(path, Lines(version, wrong)), "sales.lines_invalid", everyField);

        // Nothing but retired products keeps the product's own code, again with every line.
        (Guid, string, string, string)[] gone = [(retired, "1", "1.00", "0"), (_product, "1", "1.00", "0"), (retired, "1", "1.00", "0")];
        await AssertNamedAsync(
            await _sales.PostJsonAsync("/api/sales/orders", Lines(null, gone)),
            "sales.product_invalid",
            "/lines/0/productId", "/lines/2/productId");

        // A number that cannot be read is named on every line too.
        (Guid, string, string, string)[] unread = [(_product, "1 000", "1.00", "0"), (_product, "1", "abc", "ten")];
        string[] unreadFields = ["/lines/0/quantity", "/lines/1/discountPercent", "/lines/1/unitPrice"];
        await AssertNamedAsync(await _sales.PostJsonAsync("/api/sales/orders", Lines(null, unread)), "sales.amount_format", unreadFields);
        await AssertNamedAsync(await _sales.PutJsonAsync(path, Lines(version, unread)), "sales.amount_format", unreadFields);

        Assert.Equal(before, await _sales.Client.GetStringAsync(path, Ct));
    }

    [Fact]
    public async Task An_order_over_500_lines_is_refused_before_any_product_is_looked_up()
    {
        // No line names a product of the company, so an answer about the number of lines came before any look-up.
        var unknown = Long(501, () => Guid.NewGuid());
        await AssertTooLongAsync(await _sales.PostJsonAsync("/api/sales/orders", unknown));

        var created = await _sales.PostJsonAsync("/api/sales/orders", Long(500, () => _product));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var order = await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var path = $"/api/sales/orders/{order.GetProperty("id").GetGuid()}";

        await AssertTooLongAsync(await _sales.PutJsonAsync(path, Long(501, () => Guid.NewGuid(), order.GetProperty("version").GetInt32())));
    }

    [Fact]
    public async Task A_saved_order_over_500_lines_can_still_be_read_and_closed()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var created = await _sales.PostJsonAsync("/api/sales/orders", Long(500, () => _product));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var path = $"/api/sales/orders/{id}";

        // The 501st line, as a version without the limit saved it.
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct))
        {
            await using var insert = new NpgsqlCommand(
                """
                INSERT INTO sales.order_lines
                SELECT (jsonb_populate_record(line, jsonb_build_object('id', gen_random_uuid(), 'line_no', line.line_no + 1))).*
                FROM sales.order_lines line WHERE order_id = @order ORDER BY line_no DESC LIMIT 1
                """,
                owner);
            insert.Parameters.AddWithValue("order", id);
            Assert.Equal(1, await insert.ExecuteNonQueryAsync(Ct));
        }

        var read = await _sales.Client.GetFromJsonAsync<JsonElement>(path, Ct);
        var lines = read.GetProperty("lines").EnumerateArray().Select(line => line.GetProperty("id").GetGuid()).ToList();
        Assert.Equal(501, lines.Count);

        Assert.Equal(HttpStatusCode.OK, (await _sales.PostJsonAsync($"{path}/mark-for-deletion", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _sales.PostJsonAsync($"{path}/unmark-for-deletion", new { })).StatusCode);

        // All of it at once is more than one invoice holds; in two parts the whole order is invoiced.
        await AssertTooLongAsync(await _sales.PostJsonAsync(
            $"{path}/invoice", new { issueDate = _sales.Today, warehouseId = warehouse }));
        foreach (var part in lines.Chunk(500))
        {
            var invoiced = await _sales.PostJsonAsync($"{path}/invoice", new
            {
                issueDate = _sales.Today,
                warehouseId = warehouse,
                lines = part.Select(line => new { orderLineId = line, quantity = "1" }),
            });
            Assert.True(invoiced.StatusCode == HttpStatusCode.Created, await invoiced.Content.ReadAsStringAsync(Ct));
        }

        Assert.Equal("invoiced", (await _sales.Client.GetFromJsonAsync<JsonElement>(path, Ct)).GetProperty("status").GetString());
    }

    private object Long(int count, Func<Guid> product, int? version = null) => new
    {
        customerId = _customer,
        orderDate = "2026-11-28",
        version,
        lines = Enumerable.Range(0, count)
            .Select(_ => new { productId = product(), quantity = "1", unitPrice = "1.00", discountPercent = "0" })
            .ToArray(),
    };

    /// <summary>The refusal names the limit and says what to do (decision 174).</summary>
    private static async Task AssertTooLongAsync(HttpResponseMessage response)
    {
        Assert.Equal((HttpStatusCode.BadRequest, "sales.too_many_lines"), (response.StatusCode, await SalesHarness.CodeOf(response)));
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(
            "A document has at most 500 lines: split it into two documents.",
            Assert.Single(problem.GetProperty("errors").GetProperty("/lines").EnumerateArray()).GetString());
    }

    private static async Task AssertNamedAsync(HttpResponseMessage response, string code, params string[] pointers)
    {
        Assert.Equal((HttpStatusCode.BadRequest, code), (response.StatusCode, await SalesHarness.CodeOf(response)));
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(pointers, problem.GetProperty("errors").EnumerateObject().Select(error => error.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>The refusal points at the field of the second line, the one out of range (decision 174).</summary>
    private static async Task AssertRefusedAsync(HttpResponseMessage response, string field)
    {
        Assert.Equal((HttpStatusCode.BadRequest, "sales.lines_invalid"), (response.StatusCode, await SalesHarness.CodeOf(response)));
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal($"/lines/1/{field}", Assert.Single(problem.GetProperty("errors").EnumerateObject()).Name);
    }

    private object Order(string quantity, string unitPrice, string discountPercent, int? version = null) => new
    {
        customerId = _customer,
        orderDate = "2026-11-28",
        version,
        lines = new[]
        {
            new { productId = _product, quantity = "1", unitPrice = "1.00", discountPercent = "0" },
            new { productId = _product, quantity, unitPrice, discountPercent },
        },
    };
}
