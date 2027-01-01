using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// What answered 500 before (ERPCO-1008, audit 1002 L1 and L2): a control character in the comment of an order or invoice, and
/// a sales document dated far ahead. Each is a 400 that names its field, and nothing is saved.
/// </summary>
public sealed class DocumentInputTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Last = "9999-12-31";

    private SalesHarness _sales = null!;

    private Guid _warehouse;

    private Guid _customer;

    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "sales-input");
        await _sales.InitializeAsync();
        _warehouse = await _sales.CreateWarehouseAsync();
        _customer = await _sales.CreateCustomerAsync();
        _product = await _sales.CreateProductAsync();
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(_warehouse, _product, 20m, 10.00m));
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task A_control_character_in_a_comment_is_refused_on_every_save_and_nothing_changes()
    {
        const string bad = "a\u0000b";
        const string code = "sales.comment_characters";

        await RefusedAsync(await _sales.PostJsonAsync("/api/sales/orders", Order(comment: bad)), code, "/comment");
        await RefusedAsync(await _sales.PostJsonAsync("/api/sales/invoices", Invoice(comment: bad)), code, "/comment");
        Assert.Empty((await ReadAsync("/api/sales/orders")).EnumerateArray());
        Assert.Empty((await ReadAsync("/api/sales/invoices")).EnumerateArray());

        var order = await CreatedAsync("/api/sales/orders", Order(comment: "kept"));
        var invoice = await CreatedAsync("/api/sales/invoices", Invoice(comment: "kept"));
        await RefusedAsync(
            await _sales.PutJsonAsync($"/api/sales/orders/{order}", Order(comment: bad, version: await VersionAsync("orders", order))),
            code,
            "/comment");
        await RefusedAsync(
            await _sales.PutJsonAsync($"/api/sales/invoices/{invoice}", Invoice(comment: bad, version: await VersionAsync("invoices", invoice))),
            code,
            "/comment");
        Assert.Equal("kept", (await ReadAsync($"/api/sales/orders/{order}")).GetProperty("comment").GetString());
        Assert.Equal("kept", (await ReadAsync($"/api/sales/invoices/{invoice}")).GetProperty("comment").GetString());
    }

    [Fact]
    public async Task A_comment_keeps_its_line_breaks_and_tabs()
    {
        var order = await CreatedAsync("/api/sales/orders", Order(comment: "first\nsecond\tthird"));

        Assert.Equal("first\nsecond\tthird", (await ReadAsync($"/api/sales/orders/{order}")).GetProperty("comment").GetString());
    }

    [Fact]
    public async Task An_order_dated_far_ahead_is_refused_and_the_last_allowed_day_is_taken()
    {
        await RefusedAsync(await _sales.PostJsonAsync("/api/sales/orders", Order(orderDate: Last)), "sales.date_too_far", "/orderDate");
        await RefusedAsync(
            await _sales.PostJsonAsync("/api/sales/orders", Order(orderDate: "2101-01-01")), "sales.date_too_far", "/orderDate");
        Assert.Empty((await ReadAsync("/api/sales/orders")).EnumerateArray());

        var order = await CreatedAsync("/api/sales/orders", Order(orderDate: "2100-12-31"));
        await RefusedAsync(
            await _sales.PutJsonAsync($"/api/sales/orders/{order}", Order(orderDate: Last, version: await VersionAsync("orders", order))),
            "sales.date_too_far",
            "/orderDate");
        Assert.Equal("2100-12-31", (await ReadAsync($"/api/sales/orders/{order}")).GetProperty("orderDate").GetString());
    }

    [Fact]
    public async Task An_invoice_dated_far_ahead_is_refused_with_every_such_date_named()
    {
        // The issue date alone answered 500: the due date is counted from it past the last date there is.
        await RefusedAsync(
            await _sales.PostJsonAsync("/api/sales/invoices", Invoice(issueDate: Last)), "sales.date_too_far", "/issueDate");
        await RefusedAsync(
            await _sales.PostJsonAsync("/api/sales/invoices", Invoice(issueDate: Last, saleDate: Last, dueDate: Last)),
            "sales.date_too_far",
            "/issueDate",
            "/saleDate",
            "/dueDate");
        await RefusedAsync(
            await _sales.PostJsonAsync("/api/sales/invoices", Invoice(dueDate: Last)), "sales.date_too_far", "/dueDate");
        Assert.Empty((await ReadAsync("/api/sales/invoices")).EnumerateArray());

        var invoice = await CreatedAsync("/api/sales/invoices", Invoice());
        await RefusedAsync(
            await _sales.PutJsonAsync(
                $"/api/sales/invoices/{invoice}", Invoice(issueDate: Last, version: await VersionAsync("invoices", invoice))),
            "sales.date_too_far",
            "/issueDate");
        Assert.Equal(_sales.Today, (await ReadAsync($"/api/sales/invoices/{invoice}")).GetProperty("issueDate").GetString());
    }

    [Fact]
    public async Task An_invoice_from_an_order_and_a_credit_note_dated_far_ahead_are_refused()
    {
        var order = await CreatedAsync("/api/sales/orders", Order());
        await RefusedAsync(
            await _sales.PostJsonAsync($"/api/sales/orders/{order}/invoice", new { issueDate = Last, warehouseId = _warehouse }),
            "sales.date_too_far",
            "/issueDate");
        Assert.Empty((await ReadAsync("/api/sales/invoices")).EnumerateArray());

        var invoice = await CreatedAsync("/api/sales/invoices", Invoice());
        var posted = await _sales.PostAndReadAsync(invoice);
        var line = posted.GetProperty("lines")[0].GetProperty("id").GetGuid();
        await RefusedAsync(
            await _sales.PostJsonAsync(
                $"/api/sales/invoices/{invoice}/credit-notes",
                new { issueDate = Last, lines = new[] { new { invoiceLineId = line, quantity = "1" } } }),
            "sales.date_too_far",
            "/issueDate");
    }

    private object Order(string? orderDate = null, string? comment = null, int? version = null) => new
    {
        customerId = _customer,
        orderDate = orderDate ?? _sales.Today,
        warehouseId = _warehouse,
        comment,
        version,
        lines = new[] { Line() },
    };

    private object Invoice(
        string? issueDate = null, string? saleDate = null, string? dueDate = null, string? comment = null, int? version = null) => new
    {
        customerId = _customer,
        issueDate = issueDate ?? _sales.Today,
        saleDate,
        dueDate,
        warehouseId = _warehouse,
        comment,
        version,
        lines = new[] { Line() },
    };

    private object Line() => new { productId = _product, quantity = "1", unitPrice = "100.00", discountPercent = "0" };

    private static async Task RefusedAsync(HttpResponseMessage response, string code, params string[] fields)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{(int) response.StatusCode}: {body}");
        using var problem = JsonDocument.Parse(body);
        Assert.Equal(code, problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(
            fields.Order(StringComparer.Ordinal),
            problem.RootElement.GetProperty("errors").EnumerateObject().Select(entry => entry.Name).Order(StringComparer.Ordinal));
    }

    private async Task<Guid> CreatedAsync(string path, object body)
    {
        var response = await _sales.PostJsonAsync(path, body);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{path} was refused: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<int> VersionAsync(string kind, Guid id) => (await ReadAsync($"/api/sales/{kind}/{id}")).GetProperty("version").GetInt32();

    private async Task<JsonElement> ReadAsync(string path)
    {
        var response = await _sales.Client.GetAsync(path, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path} answered {(int) response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }
}
