using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// Orders and invoices carry a comment, editable while draft and copied from the order to its invoice, and the
/// user who created them, taken from the session and never from the request. A posted invoice's comment never changes, and another
/// company sees neither.
/// </summary>
public sealed class DocumentCommentTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private static readonly string Today = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private SalesHarness _sales = null!;

    private Guid _warehouse;

    private Guid _customer;

    private Guid _product;

    private Guid _user;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "sales-comment");
        await _sales.InitializeAsync();
        _warehouse = await _sales.CreateWarehouseAsync();
        _customer = await _sales.CreateCustomerAsync();
        _product = await _sales.CreateProductAsync();
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(_warehouse, _product, 20m, 10.00m));
        _user = (await ReadAsync("/bff/user")).GetProperty("userId").GetGuid();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task The_order_comment_is_copied_to_its_invoice_and_both_name_their_creator()
    {
        var order = await OrderAsync("  Deliver before noon, ring the gate.  ");
        var read = await ReadAsync($"/api/sales/orders/{order}");
        Assert.Equal("Deliver before noon, ring the gate.", read.GetProperty("comment").GetString());
        Assert.Equal(_user, read.GetProperty("createdBy").GetGuid());

        var listed = Assert.Single(
            (await ReadAsync("/api/sales/orders")).EnumerateArray(),
            row => row.GetProperty("id").GetGuid() == order);
        Assert.Equal("Deliver before noon, ring the gate.", listed.GetProperty("comment").GetString());

        var response = await _sales.PostJsonAsync($"/api/sales/orders/{order}/invoice", new { issueDate = Today, warehouseId = _warehouse });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("Deliver before noon, ring the gate.", created.GetProperty("comment").GetString());
        Assert.Equal(_user, created.GetProperty("createdBy").GetGuid());

        var invoice = await ReadAsync($"/api/sales/invoices/{created.GetProperty("id").GetGuid()}");
        Assert.Equal("Deliver before noon, ring the gate.", invoice.GetProperty("comment").GetString());
    }

    [Fact]
    public async Task A_draft_comment_changes_but_a_posted_invoice_keeps_its_comment()
    {
        var invoice = await InvoiceAsync("first");
        var edited = await _sales.PutJsonAsync($"/api/sales/invoices/{invoice}", InvoiceBody("second", await VersionAsync(invoice)));
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        Assert.Equal("second", (await ReadAsync($"/api/sales/invoices/{invoice}")).GetProperty("comment").GetString());

        await _sales.TrackedAsync(async () => Assert.Equal(HttpStatusCode.OK, (await _sales.PostAsync(invoice)).StatusCode));
        var refused = await _sales.PutJsonAsync($"/api/sales/invoices/{invoice}", InvoiceBody("third", await VersionAsync(invoice)));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("sales.invoice_posted", await SalesHarness.CodeOf(refused));
        Assert.Equal("second", (await ReadAsync($"/api/sales/invoices/{invoice}")).GetProperty("comment").GetString());
    }

    [Fact]
    public async Task The_creator_comes_from_the_session_never_from_the_request()
    {
        var stranger = Guid.NewGuid();
        var body = new Dictionary<string, object?>
        {
            ["customerId"] = _customer,
            ["issueDate"] = Today,
            ["warehouseId"] = _warehouse,
            ["createdBy"] = stranger,
            ["lines"] = new[] { ProductLine() },
        };
        var response = await _sales.PostJsonAsync("/api/sales/invoices", body);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"the invoice was refused: {await response.Content.ReadAsStringAsync(Ct)}");
        var invoice = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        Assert.Equal(_user, (await ReadAsync($"/api/sales/invoices/{invoice}")).GetProperty("createdBy").GetGuid());

        var posted = await _sales.PostAndReadAsync(invoice);
        var line = posted.GetProperty("lines")[0].GetProperty("id").GetGuid();
        var credit = await _sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { lines = new[] { new { invoiceLineId = line, quantity = "1" } } });
        Assert.Equal(HttpStatusCode.Created, credit.StatusCode);
        var note = await credit.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(_user, note.GetProperty("createdBy").GetGuid());
        Assert.Equal(JsonValueKind.Null, note.GetProperty("comment").ValueKind);
    }

    [Fact]
    public async Task A_comment_over_1000_characters_is_refused_and_1000_is_accepted()
    {
        var order = await _sales.PostJsonAsync("/api/sales/orders", OrderBody(new string('x', 1001)));
        Assert.Equal(HttpStatusCode.BadRequest, order.StatusCode);
        Assert.Equal("sales.comment_invalid", await SalesHarness.CodeOf(order));

        var invoice = await _sales.PostJsonAsync("/api/sales/invoices", InvoiceBody(new string('x', 1001)));
        Assert.Equal(HttpStatusCode.BadRequest, invoice.StatusCode);
        Assert.Equal("sales.comment_invalid", await SalesHarness.CodeOf(invoice));

        var longest = await OrderAsync(new string('x', 1000));
        Assert.Equal(1000, (await ReadAsync($"/api/sales/orders/{longest}")).GetProperty("comment").GetString()!.Length);
    }

    [Fact]
    public async Task Another_company_sees_neither_the_comment_nor_the_creator()
    {
        var order = await OrderAsync("private note");
        var invoice = await InvoiceAsync("private note");

        await using var other = new SalesHarness(postgres, "sales-comment-other");
        await other.InitializeAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await other.Client.GetAsync($"/api/sales/orders/{order}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Client.GetAsync($"/api/sales/invoices/{invoice}", Ct)).StatusCode);
        var orders = await other.Client.GetStringAsync("/api/sales/orders", Ct);
        var invoices = await other.Client.GetStringAsync("/api/sales/invoices", Ct);
        Assert.DoesNotContain("private note", orders, StringComparison.Ordinal);
        Assert.DoesNotContain("private note", invoices, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_order_and_invoice_exports_end_with_the_comment_and_the_creator()
    {
        var order = await OrderAsync("Deliver before noon, ring the gate.");
        var invoice = await InvoiceAsync("Leave at reception");

        var orders = await CsvAsync("/api/sales/orders/export?format=csv");
        Assert.EndsWith(",Comment,Responsible id", orders[0], StringComparison.Ordinal);
        var orderRow = Assert.Single(orders, line => line.StartsWith(order.ToString(), StringComparison.Ordinal));
        Assert.EndsWith($",\"Deliver before noon, ring the gate.\",{_user}", orderRow, StringComparison.Ordinal);

        var invoices = await CsvAsync("/api/sales/invoices/export?format=csv");
        Assert.EndsWith(",Comment,Responsible id", invoices[0], StringComparison.Ordinal);
        var invoiceRow = Assert.Single(invoices, line => line.StartsWith(invoice.ToString(), StringComparison.Ordinal));
        Assert.EndsWith($",Leave at reception,{_user}", invoiceRow, StringComparison.Ordinal);
    }

    private static Dictionary<string, object?> Line() => new()
    {
        ["productId"] = null,
        ["quantity"] = "1",
        ["unitPrice"] = "100.00",
        ["discountPercent"] = "0",
    };

    private object OrderBody(string? comment) => new
    {
        customerId = _customer,
        orderDate = Today,
        warehouseId = _warehouse,
        comment,
        lines = new[] { ProductLine() },
    };

    private object InvoiceBody(string? comment, int? version = null) => new
    {
        customerId = _customer,
        issueDate = Today,
        warehouseId = _warehouse,
        comment,
        version,
        lines = new[] { ProductLine() },
    };

    private Dictionary<string, object?> ProductLine()
    {
        var line = Line();
        line["productId"] = _product;
        return line;
    }

    private async Task<Guid> OrderAsync(string? comment)
    {
        var response = await _sales.PostJsonAsync("/api/sales/orders", OrderBody(comment));
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"the order was refused: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<Guid> InvoiceAsync(string? comment)
    {
        var response = await _sales.PostJsonAsync("/api/sales/invoices", InvoiceBody(comment));
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"the invoice was refused: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<int> VersionAsync(Guid invoice) => (await ReadAsync($"/api/sales/invoices/{invoice}")).GetProperty("version").GetInt32();

    private async Task<string[]> CsvAsync(string path)
    {
        var response = await _sales.Client.GetAsync(path, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path} answered {(int) response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        var text = System.Text.Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync(Ct)).TrimStart('\uFEFF');
        return text.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
    }

    private async Task<JsonElement> ReadAsync(string path)
    {
        var response = await _sales.Client.GetAsync(path, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path} answered {(int) response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }
}
