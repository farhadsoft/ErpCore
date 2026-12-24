using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Reporting;

/// <summary>
/// The contract reads behind the reports at a chosen price (ERPCO-601), asked as the reports will ask them: in the host's own scope
/// with the company published, so every read is under row-level security. One host per class, one company per Fact.
/// </summary>
public sealed class ReportContractReadTests(PostgresFixture postgres, SharedHost shared)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<SharedHost>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = SalesHarness.OnHost(await shared.EnsureStartedAsync(postgres), "report-reads");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task Posted_lines_carry_the_shop_and_the_sale_date_and_a_credit_note_the_date_of_its_sale()
    {
        var main = await _sales.CreateWarehouseAsync("MAIN");
        var branch = await _sales.CreateWarehouseAsync("BRANCH");
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(main, product, 10m, 1m);
        await _sales.ReceiveAsync(branch, product, 10m, 1m);

        var (sold, line) = await SellAsync(customer, main, product, 3m, "2026-10-05", saleDate: "2026-10-02");
        var (other, _) = await SellAsync(customer, branch, product, 2m, "2026-10-06", saleDate: "2026-10-06");
        var lowered = await CreditAsync(sold, new { issueDate = "2026-11-03", kind = "price", lines = new[] { new { invoiceLineId = line, newUnitPrice = "15" } } });
        var returned = await CreditAsync(sold, new { issueDate = "2026-11-04", lines = new[] { new { invoiceLineId = line, quantity = "1" } } });

        var all = (await LinesAsync(_sales.Tenant, null)).ToDictionary(row => row.InvoiceId);
        Assert.Equal(4, all.Count);
        Assert.Equal((main, new DateOnly(2026, 10, 2), null), Dates(all[sold]));
        Assert.Equal((branch, new DateOnly(2026, 10, 6), null), Dates(all[other]));
        Assert.Equal((main, new DateOnly(2026, 11, 3), new DateOnly(2026, 10, 2)), Dates(all[lowered]));
        Assert.Equal((main, new DateOnly(2026, 11, 4), new DateOnly(2026, 10, 2)), Dates(all[returned]));
        Assert.Equal(0m, all[lowered].Quantity);
        Assert.Equal(1m, all[returned].Quantity);

        Assert.Equal([other], (await LinesAsync(_sales.Tenant, [branch])).Select(row => row.InvoiceId));
        Assert.Equal(4, (await LinesAsync(_sales.Tenant, [main, branch])).Count);
        // No shop is not every shop.
        Assert.Empty(await LinesAsync(_sales.Tenant, []));

        // The return is in November's report; its sale, in October, is only its date.
        var november = await AskAsync<ISalesInvoiceQuery, IReadOnlyList<PostedLineInfo>>(
            _sales.Tenant,
            query => query.PostedLinesAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), [main], Ct));
        Assert.Equal([lowered, returned], november.Select(row => row.InvoiceId));

        Assert.Empty(await LinesAsync(TenantId.New(), null));
        Assert.Empty(await LinesAsync(TenantId.New(), [main]));
    }

    [Fact]
    public async Task Costs_per_document_and_product_add_up_to_the_stored_cost_of_the_document()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync("P-1");
        var second = await _sales.CreateProductAsync("P-2");
        var service = await _sales.CreateProductAsync("S-1", kind: "service");
        // 3000 x 0.3333 = 999.90 and 1 x 0.10: 3001 worth 1000.00. The average is 0.3332, so unit cost x quantity makes only 999.93.
        await _sales.ReceiveAsync(warehouse, product, 3000m, 0.3333m);
        await _sales.ReceiveAsync(warehouse, product, 1m, 0.10m);
        await _sales.ReceiveAsync(warehouse, second, 5m, 2m);

        // The same product on two lines, another product and a service.
        var drafted = await _sales.PostJsonAsync(
            "/api/sales/invoices",
            new
            {
                customerId = customer,
                issueDate = "2026-11-28",
                warehouseId = warehouse,
                lines = new[]
                {
                    new { productId = product, quantity = "1000", unitPrice = "1", discountPercent = "0" },
                    new { productId = product, quantity = "2001", unitPrice = "1", discountPercent = "0" },
                    new { productId = second, quantity = "2", unitPrice = "3", discountPercent = "0" },
                    new { productId = service, quantity = "1", unitPrice = "50", discountPercent = "0" },
                },
            });
        Assert.True(drafted.StatusCode == HttpStatusCode.Created, await drafted.Content.ReadAsStringAsync(Ct));
        var invoice = (await drafted.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var posted = await _sales.PostAndReadAsync(invoice);
        var lines = posted.GetProperty("lines").EnumerateArray().ToList();
        var line = lines.Single(row => SalesHarness.Amount(row.GetProperty("quantity")) == 1000m).GetProperty("id").GetGuid();

        var returned = await CreditAsync(invoice, new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = line, quantity = "500" } } });
        var lowered = await CreditAsync(invoice, new { issueDate = "2026-11-28", kind = "price", lines = new[] { new { invoiceLineId = line, newUnitPrice = "0.5" } } });
        // A write-off is not a sale: it belongs to no document asked for.
        var writeOff = await _sales.PostJsonAsync(
            "/api/inventory/issues",
            new { warehouseId = warehouse, lines = new[] { new { productId = second, quantity = "1" } } });
        Assert.Equal(HttpStatusCode.Created, writeOff.StatusCode);

        var costs = await CostsAsync(_sales.Tenant, [invoice], [returned, lowered]);

        Assert.Equal(3, costs.Count);
        Assert.Equal(1000.00m, costs[(invoice, product)]);
        Assert.Equal(4.00m, costs[(invoice, second)]);
        Assert.Equal(166.60m, costs[(returned, product)]);
        Assert.Equal(1004.00m, SalesHarness.Amount(posted.GetProperty("cost")));

        // An id is looked up as what the caller says it is, and another company sees nothing.
        Assert.Empty(await CostsAsync(_sales.Tenant, [returned], [invoice]));
        Assert.Empty(await CostsAsync(_sales.Tenant, [], []));
        await using var stranger = await StrangerAsync();
        Assert.Empty(await CostsAsync(stranger.Tenant, [invoice], [returned]));
    }

    [Fact]
    public async Task Each_pair_gets_the_price_that_held_on_its_own_date_and_the_cost_list_answers_only_its_own_read()
    {
        var product = await _sales.CreateProductAsync("P-1");
        var second = await _sales.CreateProductAsync("P-2");
        var sale = await ListIdAsync("Sales");
        var cost = await ListIdAsync("Cost");
        await SetPriceAsync(sale, product, "5", "2026-01-10");
        await SetPriceAsync(sale, product, "7.1234", "2026-03-01");
        await SetPriceAsync(sale, second, "9", "2026-02-01");
        await SetPriceAsync(cost, product, "3.4321", "2026-01-10");

        ProductOnDate before = new(product, new DateOnly(2026, 1, 9));
        ProductOnDate first = new(product, new DateOnly(2026, 1, 10));
        ProductOnDate last = new(product, new DateOnly(2026, 2, 28));
        ProductOnDate changed = new(product, new DateOnly(2026, 3, 1));
        ProductOnDate other = new(second, new DateOnly(2026, 2, 28));
        ProductOnDate unknown = new(Guid.NewGuid(), new DateOnly(2026, 3, 1));
        ProductOnDate[] wanted = [before, first, last, changed, other, unknown];

        var prices = await PricesAsync(_sales.Tenant, sale, wanted);
        Assert.Equal(4, prices.Count);
        Assert.Equal(new PriceListPrice(5m, new DateOnly(2026, 1, 10)), prices[first]);
        Assert.Equal(new PriceListPrice(5m, new DateOnly(2026, 1, 10)), prices[last]);
        Assert.Equal(new PriceListPrice(7.1234m, new DateOnly(2026, 3, 1)), prices[changed]);
        Assert.Equal(new PriceListPrice(9m, new DateOnly(2026, 2, 1)), prices[other]);
        Assert.Empty(await PricesAsync(_sales.Tenant, sale, []));

        // The names say the opposite now: the cost list is known by its kind.
        await PostgresServer.ExecuteAsync(
            postgres.MigrationsConnectionString,
            $"UPDATE catalog.price_lists SET name = 'Alış' WHERE id = '{cost}'; UPDATE catalog.price_lists SET name = 'Cost' WHERE id = '{sale}'");

        // The cost list asked by its id reads as a list that does not exist; only its own read answers with it.
        Assert.Empty(await PricesAsync(_sales.Tenant, cost, wanted));
        Assert.Empty(await PricesAsync(_sales.Tenant, Guid.NewGuid(), wanted));
        Assert.Equal(cost, (await CostListAsync(_sales.Tenant))?.Id);
        var costPrices = await CostPricesAsync(_sales.Tenant, wanted);
        Assert.Equal([first, last, changed], costPrices.Keys.OrderBy(pair => pair.Date));
        Assert.All(costPrices.Values, price => Assert.Equal(3.4321m, price.UnitPrice));

        // Another company has a cost list of its own, and none of these prices.
        await using var stranger = await StrangerAsync();
        Assert.Empty(await PricesAsync(stranger.Tenant, sale, wanted));
        Assert.Empty(await CostPricesAsync(stranger.Tenant, wanted));
        var theirs = await CostListAsync(stranger.Tenant);
        Assert.NotNull(theirs);
        Assert.NotEqual(cost, theirs.Id);
    }

    [Fact]
    public async Task Labels_are_read_for_many_products_and_a_product_is_found_by_its_whole_barcode_only()
    {
        var product = await _sales.CreateProductAsync("P-1");
        var second = await _sales.CreateProductAsync("P-2");
        var added = await _sales.PostJsonAsync($"/api/catalog/products/{product}/barcodes", new { code = "4006381333931", kind = "ean13" });
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);

        var labels = await LabelsAsync(_sales.Tenant, [product, second, Guid.NewGuid()]);
        Assert.Equal(2, labels.Count);
        Assert.Equal(new ProductLabel("Widget", "P-1", "C62"), labels[product]);
        Assert.Equal(new ProductLabel("Widget", "P-2", "C62"), labels[second]);
        Assert.Empty(await LabelsAsync(_sales.Tenant, []));
        Assert.Empty(await LabelsAsync(TenantId.New(), [product]));

        Assert.Equal(product, await BarcodeAsync(_sales.Tenant, " 4006381333931 "));
        Assert.All(
            new[] { "400638133393", "006381333931", "%", string.Empty, " ", "4006381333931\0", new string('4', 65) },
            text => Assert.Null(BarcodeAsync(_sales.Tenant, text).GetAwaiter().GetResult()));
        Assert.Null(await BarcodeAsync(TenantId.New(), "4006381333931"));
    }

    private static (Guid? Warehouse, DateOnly SaleDate, DateOnly? OriginalSaleDate) Dates(PostedLineInfo line) =>
        (line.WarehouseId, line.SaleDate, line.OriginalSaleDate);

    private async Task<TAnswer> AskAsync<TQuery, TAnswer>(TenantId tenant, Func<TQuery, Task<TAnswer>> ask)
        where TQuery : notnull
    {
        await using var scope = _sales.Handler.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = tenant;
        return await ask(scope.ServiceProvider.GetRequiredService<TQuery>());
    }

    private Task<IReadOnlyList<PostedLineInfo>> LinesAsync(TenantId tenant, Guid[]? warehouses) =>
        AskAsync<ISalesInvoiceQuery, IReadOnlyList<PostedLineInfo>>(tenant, query => query.PostedLinesAsync(null, null, warehouses, Ct));

    private async Task<Dictionary<(Guid Document, Guid Product), decimal>> CostsAsync(TenantId tenant, Guid[] invoices, Guid[] creditNotes)
    {
        var rows = await AskAsync<ISalesCostQuery, IReadOnlyList<SalesDocumentCost>>(tenant, query => query.CostsAsync(invoices, creditNotes, Ct));
        Assert.All(rows, row => Assert.Equal("PLN", row.Cost.Currency.Code));
        return rows.ToDictionary(row => (row.DocumentId, row.ProductId), row => row.Cost.Amount);
    }

    private Task<IReadOnlyDictionary<ProductOnDate, PriceListPrice>> PricesAsync(TenantId tenant, Guid list, ProductOnDate[] wanted) =>
        AskAsync<IPriceListQuery, IReadOnlyDictionary<ProductOnDate, PriceListPrice>>(tenant, query => query.PricesAsync(list, wanted, Ct));

    private Task<PriceListInfo?> CostListAsync(TenantId tenant) =>
        AskAsync<ICostPriceListQuery, PriceListInfo?>(tenant, query => query.FindAsync(Ct));

    private Task<IReadOnlyDictionary<ProductOnDate, PriceListPrice>> CostPricesAsync(TenantId tenant, ProductOnDate[] wanted) =>
        AskAsync<ICostPriceListQuery, IReadOnlyDictionary<ProductOnDate, PriceListPrice>>(tenant, query => query.PricesAsync(wanted, Ct));

    private Task<IReadOnlyDictionary<Guid, ProductLabel>> LabelsAsync(TenantId tenant, Guid[] ids) =>
        AskAsync<IProductQuery, IReadOnlyDictionary<Guid, ProductLabel>>(tenant, query => query.GetLabelsAsync(ids, Ct));

    private Task<Guid?> BarcodeAsync(TenantId tenant, string code) =>
        AskAsync<IProductQuery, Guid?>(tenant, query => query.FindByBarcodeAsync(code, Ct));

    private async Task<SalesHarness> StrangerAsync()
    {
        var stranger = SalesHarness.OnHost(_sales.Handler, "report-reads-other");
        await stranger.InitializeAsync();
        return stranger;
    }

    private async Task<(Guid Invoice, Guid Line)> SellAsync(
        Guid customer,
        Guid warehouse,
        Guid product,
        decimal quantity,
        string issueDate,
        string saleDate)
    {
        var invoice = await _sales.DraftAsync(customer, warehouse, product, quantity, 20m, issueDate, saleDate);
        var posted = await _sales.PostAndReadAsync(invoice);
        return (invoice, posted.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid());
    }

    private async Task<Guid> CreditAsync(Guid invoice, object body)
    {
        var response = await _sales.PostJsonAsync($"/api/sales/invoices/{invoice}/credit-notes", body);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        var note = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        await _sales.PostAndReadAsync(note);
        return note;
    }

    private async Task<Guid> ListIdAsync(string name) =>
        (await _sales.Client.GetFromJsonAsync<JsonElement>("/api/catalog/price-lists", Ct)).EnumerateArray()
            .Single(list => list.GetProperty("name").GetString() == name)
            .GetProperty("id")
            .GetGuid();

    private async Task SetPriceAsync(Guid list, Guid product, string unitPrice, string validFrom)
    {
        await _sales.PutJsonAsync("/api/catalog/price-settings", new { allowPastDates = true });
        var response = await _sales.PutJsonAsync($"/api/catalog/price-lists/{list}/items", new { productId = product, unitPrice, validFrom });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
    }
}
