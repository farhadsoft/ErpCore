using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// Decision 174 for credit notes and sales from an order (GH #1440): every wrong line at once, each with its number, the goods, the
/// values and a pointer; another credit note is named by its number, never to somebody who may not see its shop.
/// </summary>
public sealed class LineFaultTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;
    private Guid _warehouse;
    private Guid _customer;
    private Guid _bread;
    private Guid _milk;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "sales-line-faults");
        await _sales.InitializeAsync();
        _warehouse = await _sales.CreateWarehouseAsync();
        _customer = await _sales.CreateCustomerAsync();
        _bread = await _sales.CreateProductAsync("P-1");
        _milk = await _sales.CreateProductAsync("P-2");
        await _sales.ReceiveAsync(_warehouse, _bread, 20m, 1.00m);
        await _sales.ReceiveAsync(_warehouse, _milk, 20m, 1.00m);
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task A_credit_note_with_two_wrong_lines_names_both_and_no_internal_id()
    {
        var (invoice, first, second) = await PostedAsync();

        var refused = await CreditAsync(invoice, new { invoiceLineId = first, quantity = "5" }, new { invoiceLineId = second, quantity = "0" });

        var problem = await ProblemAsync(refused, HttpStatusCode.BadRequest, "sales.credit_exceeds_invoiced");
        Assert.Equal(["/lines/0/quantity", "/lines/1/quantity"], PointersOf(problem));
        var faults = problem.GetProperty("faults").EnumerateArray().ToList();
        Assert.Equal([1, 2], faults.Select(fault => fault.GetProperty("row").GetInt32()));
        Assert.Equal(["5", "0"], faults.Select(fault => fault.GetProperty("typed").GetString()));
        Assert.Equal(["3", "2"], faults.Select(fault => fault.GetProperty("allowed").GetString()));
        Assert.All(faults, fault => Assert.False(string.IsNullOrEmpty(fault.GetProperty("productName").GetString())));
        Assert.DoesNotContain(first.ToString(), problem.GetRawText());
        Assert.DoesNotContain(second.ToString(), problem.GetRawText());

        var priced = await _sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new
            {
                issueDate = "2026-11-28",
                kind = "price",
                lines = new[] { new { invoiceLineId = first, newUnitPrice = "11" }, new { invoiceLineId = second, newUnitPrice = "12" } },
            });
        var prices = await ProblemAsync(priced, HttpStatusCode.BadRequest, "sales.credit_price_invalid");
        Assert.Equal(["/lines/0/newUnitPrice", "/lines/1/newUnitPrice"], PointersOf(prices));
    }

    [Fact]
    public async Task A_sale_with_several_wrong_lines_names_every_one_on_save_and_on_change()
    {
        var retired = await _sales.CreateProductAsync("P-3");
        var marked = await _sales.PostJsonAsync($"/api/catalog/products/{retired}/mark-for-deletion", new { });
        Assert.Equal(HttpStatusCode.NoContent, marked.StatusCode);

        object Body(int? version, params (Guid Product, string Quantity, string Price, string Discount)[] lines) => new
        {
            customerId = _customer,
            issueDate = "2026-11-28",
            warehouseId = _warehouse,
            version,
            lines = lines.Select(line => new
            {
                productId = line.Product,
                quantity = line.Quantity,
                unitPrice = line.Price,
                discountPercent = line.Discount,
            }),
        };

        var created = await _sales.PostJsonAsync("/api/sales/invoices", Body(null, (_bread, "1", "10", "0")));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var invoice = await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var path = $"/api/sales/invoices/{invoice.GetProperty("id").GetGuid()}";
        var version = invoice.GetProperty("version").GetInt32();
        var before = await _sales.Client.GetStringAsync(path, Ct);

        (Guid, string, string, string)[] wrong = [(_bread, "0", "10", "101"), (_milk, "1", "10", "0"), (retired, "1", "-1", "0")];
        string[] every = ["/lines/0/discountPercent", "/lines/0/quantity", "/lines/2/productId", "/lines/2/unitPrice"];
        Assert.Equal(every, PointersOf(await ProblemAsync(
            await _sales.PostJsonAsync("/api/sales/invoices", Body(null, wrong)), HttpStatusCode.BadRequest, "sales.lines_invalid")));
        Assert.Equal(every, PointersOf(await ProblemAsync(
            await _sales.PutJsonAsync(path, Body(version, wrong)), HttpStatusCode.BadRequest, "sales.lines_invalid")));

        // Numbers that cannot be read are named on every line too.
        (Guid, string, string, string)[] unread = [(_bread, "1 000", "10", "0"), (_milk, "1", "abc", "ten")];
        Assert.Equal(
            ["/lines/0/quantity", "/lines/1/discountPercent", "/lines/1/unitPrice"],
            PointersOf(await ProblemAsync(
                await _sales.PutJsonAsync(path, Body(version, unread)), HttpStatusCode.BadRequest, "sales.amount_format")));

        Assert.Equal(before, await _sales.Client.GetStringAsync(path, Ct));
    }

    [Fact]
    public async Task A_stale_draft_names_each_moved_line_and_the_credit_note_that_moved_it()
    {
        var (invoice, first, second) = await PostedAsync();
        object[] Both(string quantity) => [new { invoiceLineId = first, quantity }, new { invoiceLineId = second, quantity }];
        var moving = await DraftedAsync(await CreditAsync(invoice, Both("2")));
        var stale = await DraftedAsync(await CreditAsync(invoice, Both("2")));
        var number = (await _sales.PostAndReadAsync(moving)).GetProperty("number").GetString()!;

        var problem = await ProblemAsync(await _sales.PostAsync(stale), HttpStatusCode.BadRequest, "sales.credit_exceeds_invoiced");

        Assert.Equal(["/lines/0/quantity", "/lines/1/quantity"], PointersOf(problem));
        Assert.All(problem.GetProperty("faults").EnumerateArray(), fault => Assert.Equal(number, fault.GetProperty("number").GetString()));
        Assert.Contains(number, problem.GetProperty("title").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_late_credit_note_names_the_latest_one()
    {
        var branch = await _sales.CreateWarehouseAsync("BRANCH");
        await _sales.ReceiveAsync(branch, _bread, 5m, 1.00m);
        var (invoice, first, _) = await PostedAsync();
        var elsewhere = await _sales.DraftAsync(_customer, branch, _bread, 2m, 10.00m);
        var elsewhereLine = (await _sales.PostAndReadAsync(elsewhere)).GetProperty("lines")[0].GetProperty("id").GetGuid();
        var older = await DraftedAsync(await CreditAsync(invoice, [new { invoiceLineId = first, quantity = "1" }], "2026-11-28"));
        var later = await DraftedAsync(await _sales.PostJsonAsync(
            $"/api/sales/invoices/{elsewhere}/credit-notes",
            new { issueDate = "2026-11-29", lines = new[] { new { invoiceLineId = elsewhereLine, quantity = "1" } } }));
        var number = (await _sales.PostAndReadAsync(later)).GetProperty("number").GetString();

        var shown = await ProblemAsync(await _sales.PostAsync(older), HttpStatusCode.Conflict, "sales.credit_note_date_before_last");
        Assert.Equal(number, shown.GetProperty("lastNumber").GetString());
    }

    [Fact]
    public async Task A_sale_with_two_wrong_lines_names_both()
    {
        var created = await _sales.PostJsonAsync("/api/sales/orders", new
        {
            customerId = _customer,
            orderDate = _sales.Today,
            warehouseId = _warehouse,
            lines = new[] { Line(_bread, "3"), Line(_milk, "2") },
        });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var order = await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var lines = order.GetProperty("lines").EnumerateArray().Select(line => line.GetProperty("id").GetGuid()).ToList();

        var refused = await _sales.PostJsonAsync(
            $"/api/sales/orders/{order.GetProperty("id").GetGuid()}/invoice",
            new { issueDate = _sales.Today, lines = new[] { new { orderLineId = lines[0], quantity = "4" }, new { orderLineId = lines[1], quantity = "7" } } });

        var problem = await ProblemAsync(refused, HttpStatusCode.Conflict, "sales.order_quantity_exceeded");
        Assert.Equal(["/lines/0/quantity", "/lines/1/quantity"], PointersOf(problem));
        var faults = problem.GetProperty("faults").EnumerateArray().ToList();
        Assert.Equal(["4", "7"], faults.Select(fault => fault.GetProperty("typed").GetString()));
        Assert.Equal(["3", "2"], faults.Select(fault => fault.GetProperty("allowed").GetString()));
        Assert.All(faults, fault => Assert.False(string.IsNullOrEmpty(fault.GetProperty("productName").GetString())));
    }

    private static object Line(Guid product, string quantity) =>
        new { productId = product, quantity, unitPrice = "10.00", discountPercent = "0" };

    /// <summary>A posted invoice of 3 and 2 units.</summary>
    private async Task<(Guid Invoice, Guid First, Guid Second)> PostedAsync()
    {
        var invoice = await DraftedAsync(await _sales.PostJsonAsync("/api/sales/invoices", new
        {
            customerId = _customer,
            issueDate = "2026-11-28",
            warehouseId = _warehouse,
            lines = new[] { Line(_bread, "3"), Line(_milk, "2") },
        }));
        var lines = (await _sales.PostAndReadAsync(invoice)).GetProperty("lines").EnumerateArray()
            .Select(line => line.GetProperty("id").GetGuid()).ToList();
        return (invoice, lines[0], lines[1]);
    }

    private Task<HttpResponseMessage> CreditAsync(Guid invoice, params object[] lines) => CreditAsync(invoice, lines, "2026-11-28");

    private Task<HttpResponseMessage> CreditAsync(Guid invoice, object[] lines, string issueDate) =>
        _sales.PostJsonAsync($"/api/sales/invoices/{invoice}/credit-notes", new { issueDate, lines });

    private static async Task<Guid> DraftedAsync(HttpResponseMessage response)
    {
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> ProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == status, $"expected {(int)status} {code}, got {(int)response.StatusCode}: {body}");
        var problem = JsonSerializer.Deserialize<JsonElement>(body);
        Assert.Equal(code, problem.GetProperty("code").GetString());
        return problem;
    }

    private static List<string> PointersOf(JsonElement problem) =>
        [.. problem.GetProperty("errors").EnumerateObject().Select(error => error.Name).Order(StringComparer.Ordinal)];
}
