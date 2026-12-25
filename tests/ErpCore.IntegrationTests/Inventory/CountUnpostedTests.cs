using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// Before a count is posted the program names the unposted invoices and returns of that warehouse that hold a counted product
/// (decision 148, audit R1325-4 S1). Such goods have left or come back while the books do not know it, so the count takes them as
/// short or surplus and posting the document moves them a second time. The read warns; nothing is refused.
/// </summary>
public sealed class CountUnpostedTests(PostgresFixture postgres, SharedHost host)
    : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private const string Path = "/api/inventory/counts/unposted-documents";

    private BffHarness _harness = null!;

    private SalesHarness _sales = null!;

    private Guid _customer;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = await host.EnsureStartedAsync(postgres);
        _sales = SalesHarness.OnHost(_harness, "count-unposted");
        await _sales.InitializeAsync();
        _customer = await _sales.CreateCustomerAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task The_count_is_told_of_an_unposted_invoice_and_is_still_posted()
    {
        var (warehouse, product) = await TenInStockAsync("A");
        var invoice = await DraftAsync(warehouse, product, 2m);
        var count = await CountAsync(warehouse, product, "8");

        var named = Assert.Single(await NamedAsync(warehouse, product));

        Assert.Equal(invoice, named.GetProperty("id").GetGuid());
        Assert.Equal("invoice", named.GetProperty("kind").GetString());
        Assert.Equal(_sales.Today, named.GetProperty("issueDate").GetString());
        Assert.Equal(_customer, named.GetProperty("customerId").GetGuid());
        var goods = Assert.Single(named.GetProperty("goods").EnumerateArray());
        Assert.Equal(product, goods.GetProperty("productId").GetGuid());
        Assert.Equal(2m, SalesHarness.Amount(goods.GetProperty("quantity")));

        // A warning only. Both postings go through, and the two goods are taken off the books twice: 8 on the shelf, 6 booked.
        await PostCountAsync(count);
        await _sales.PostAndReadAsync(invoice);
        Assert.Equal(6m, await _sales.StockAsync(warehouse, product));
    }

    [Fact]
    public async Task Posting_the_named_invoice_first_leaves_the_book_equal_to_the_shelf()
    {
        var (warehouse, product) = await TenInStockAsync("B");
        var invoice = await DraftAsync(warehouse, product, 2m);
        var count = await CountAsync(warehouse, product, "8");

        await _sales.PostAndReadAsync(invoice);

        Assert.Empty(await NamedAsync(warehouse, product));
        var refused = await _sales.PostJsonAsync($"/api/inventory/counts/{count}/post", new { });
        Assert.Equal("inventory.count_moved", await SalesHarness.CodeOf(refused));
        var recounted = await _sales.PutJsonAsync(
            $"/api/inventory/counts/{count}/lines",
            new[] { new { productId = product, countedQuantity = "8", recounted = true } });
        Assert.Equal(HttpStatusCode.OK, recounted.StatusCode);
        await PostCountAsync(count);
        Assert.Equal(8m, await _sales.StockAsync(warehouse, product));
    }

    [Fact]
    public async Task An_unposted_return_is_named_as_a_return()
    {
        var (warehouse, product) = await TenInStockAsync("C");
        var (invoice, line) = await PostedInvoiceAsync(warehouse, product, 3m);
        var note = await CreditAsync(invoice, new { invoiceLineId = line, quantity = "1" }, kind: null);

        var named = Assert.Single(await NamedAsync(warehouse, product));

        Assert.Equal(note, named.GetProperty("id").GetGuid());
        Assert.Equal("credit_note", named.GetProperty("kind").GetString());
        Assert.Equal(1m, SalesHarness.Amount(Assert.Single(named.GetProperty("goods").EnumerateArray()).GetProperty("quantity")));
    }

    [Fact]
    public async Task Only_unposted_documents_that_move_the_counted_goods_of_that_warehouse_are_named()
    {
        var (warehouse, product) = await TenInStockAsync("D");
        var (other, _) = await TenInStockAsync("D2");
        var another = await _sales.CreateProductAsync("CU-D3");
        var (invoice, line) = await PostedInvoiceAsync(warehouse, product, 1m);

        // A price correction moves no goods, a marked draft will not happen, and the other two are not what is counted.
        await CreditAsync(invoice, new { invoiceLineId = line, newUnitPrice = "90" }, kind: "price");
        var marked = await DraftAsync(warehouse, product, 1m);
        var mark = await _sales.PostJsonAsync($"/api/sales/invoices/{marked}/mark-for-deletion", new { });
        Assert.True(mark.IsSuccessStatusCode, await mark.Content.ReadAsStringAsync(Ct));
        await DraftAsync(other, product, 1m);
        await DraftAsync(warehouse, another, 1m);

        Assert.Empty(await NamedAsync(warehouse, product));
        Assert.Single(await NamedAsync(other, product));
        Assert.Single(await NamedAsync(warehouse, another));
        Assert.Empty((await ReadAsync(_sales.Client, warehouse)).GetProperty("documents").EnumerateArray());
    }

    [Fact]
    public async Task A_document_names_each_counted_product_once_with_its_summed_quantity()
    {
        var (warehouse, product) = await TenInStockAsync("E");
        var second = await _sales.CreateProductAsync("CU-E2");
        var uncounted = await _sales.CreateProductAsync("CU-E3");
        var created = await _sales.PostJsonAsync(
            "/api/sales/invoices",
            new
            {
                customerId = _customer,
                issueDate = _sales.Today,
                warehouseId = warehouse,
                lines = new[] { (product, "1"), (second, "4"), (product, "2.5"), (uncounted, "7") }
                    .Select(line => new { productId = line.Item1, quantity = line.Item2, unitPrice = "100", discountPercent = "0" })
                    .ToArray(),
            });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));

        var named = Assert.Single(await NamedAsync(warehouse, product, second));

        var goods = named.GetProperty("goods").EnumerateArray()
            .ToDictionary(row => row.GetProperty("productId").GetGuid(), row => SalesHarness.Amount(row.GetProperty("quantity")));
        Assert.Equal(2, goods.Count);
        Assert.Equal(3.5m, goods[product]);
        Assert.Equal(4m, goods[second]);
    }

    [Fact]
    public async Task The_newest_twenty_are_named_and_the_total_counts_them_all()
    {
        var (warehouse, product) = await TenInStockAsync("F");
        var oldest = await _sales.DraftAsync(_customer, warehouse, product, 1m, 100m, issueDate: _sales.TodayPlus(-1));
        for (var draft = 0; draft < 20; draft++)
        {
            await DraftAsync(warehouse, product, 1m);
        }

        var answer = await ReadAsync(_sales.Client, warehouse, product);

        Assert.Equal(21, answer.GetProperty("total").GetInt32());
        var named = answer.GetProperty("documents").EnumerateArray().Select(row => row.GetProperty("id").GetGuid()).ToList();
        Assert.Equal(20, named.Count);
        Assert.DoesNotContain(oldest, named);
    }

    [Fact]
    public async Task A_warehouse_keeper_reads_it_without_a_price_although_the_invoices_are_closed_to_them()
    {
        var (warehouse, product) = await TenInStockAsync("G");
        await DraftAsync(warehouse, product, 2m);
        var keeper = await LocationScopeSetup.MemberAsync(_harness, _sales.Client, "Warehouse");

        Assert.Equal(HttpStatusCode.Forbidden, (await keeper.Browser.GetAsync("/api/sales/invoices", Ct)).StatusCode);
        var answer = await ReadAsync(keeper.Browser, warehouse, product);

        var document = Assert.Single(answer.GetProperty("documents").EnumerateArray());
        Assert.Equal("total,documents", Fields(answer));
        Assert.Equal("id,kind,issueDate,customerId,goods", Fields(document));
        Assert.Equal("productId,quantity", Fields(Assert.Single(document.GetProperty("goods").EnumerateArray())));
    }

    [Fact]
    public async Task More_products_than_a_count_holds_are_refused()
    {
        var warehouse = await _sales.CreateWarehouseAsync("CUH");

        var response = await _sales.PostJsonAsync(
            Path,
            new { warehouseId = warehouse, productIds = Enumerable.Range(0, 501).Select(_ => Guid.CreateVersion7()).ToArray() });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static string Fields(JsonElement element) => string.Join(",", element.EnumerateObject().Select(field => field.Name));

    private async Task<(Guid Warehouse, Guid Product)> TenInStockAsync(string code)
    {
        var warehouse = await _sales.CreateWarehouseAsync("CU" + code);
        var product = await _sales.CreateProductAsync("CU-" + code);
        await _sales.ReceiveAsync(warehouse, product, 10m, 10m);
        return (warehouse, product);
    }

    private Task<Guid> DraftAsync(Guid warehouse, Guid product, decimal quantity) =>
        _sales.DraftAsync(_customer, warehouse, product, quantity, 100m, issueDate: _sales.Today);

    private async Task<(Guid Invoice, Guid Line)> PostedInvoiceAsync(Guid warehouse, Guid product, decimal quantity)
    {
        var invoice = await DraftAsync(warehouse, product, quantity);
        var posted = await _sales.PostAndReadAsync(invoice);
        return (invoice, posted.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid());
    }

    private async Task<Guid> CreditAsync(Guid invoice, object line, string? kind)
    {
        var created = await _sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = _sales.Today, kind, lines = new[] { line } });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<Guid> CountAsync(Guid warehouse, Guid product, string counted)
    {
        var created = await _sales.PostJsonAsync(
            "/api/inventory/counts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = counted } } });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task PostCountAsync(Guid count)
    {
        var posted = await _sales.PostJsonAsync($"/api/inventory/counts/{count}/post", new { });
        Assert.True(posted.StatusCode == HttpStatusCode.OK, await posted.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>The call exactly as the count screen makes it: the warehouse and the products of the lines.</summary>
    private static async Task<JsonElement> ReadAsync(HttpClient browser, Guid warehouse, params Guid[] products)
    {
        var response = await BffHarness.PostJsonAsync(browser, Path, new { warehouseId = warehouse, productIds = products });
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private async Task<List<JsonElement>> NamedAsync(Guid warehouse, params Guid[] products)
    {
        var answer = await ReadAsync(_sales.Client, warehouse, products);
        var documents = answer.GetProperty("documents").EnumerateArray().ToList();
        Assert.Equal(documents.Count, answer.GetProperty("total").GetInt32());
        return documents;
    }
}
