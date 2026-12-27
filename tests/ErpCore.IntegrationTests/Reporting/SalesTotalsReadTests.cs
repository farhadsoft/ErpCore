using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Reporting;

/// <summary>
/// The sums the database makes for the sales reports against the same lines read one by one and added up here (ERPCO-731): every
/// grouping, every filter, and the documents a sum gets wrong first.
/// </summary>
public sealed class SalesTotalsReadTests(PostgresFixture postgres, SharedHost shared)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<SharedHost>
{
    private static readonly DateOnly October = new(2026, 10, 1);

    private static readonly DateOnly EndOfNovember = new(2026, 11, 30);

    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = SalesHarness.OnHost(await shared.EnsureStartedAsync(postgres), "sales-totals");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task The_database_adds_up_what_the_lines_add_up_to_in_every_grouping_and_filter()
    {
        var main = await _sales.CreateWarehouseAsync("MAIN");
        var branch = await _sales.CreateWarehouseAsync("BRANCH");
        var first = await _sales.CreateCustomerAsync();
        var second = await _sales.CreateCustomerAsync("Beta Sp. z o.o.", "5252248481");
        var product = await _sales.CreateProductAsync("P-1");
        var other = await _sales.CreateProductAsync("P-2");
        var returnedWhole = await _sales.CreateProductAsync("P-3");
        var priceOnly = await _sales.CreateProductAsync("P-4");
        var service = await _sales.CreateProductAsync("S-1", kind: "service");
        foreach (var warehouse in new[] { main, branch })
        {
            foreach (var goods in new[] { product, other, returnedWhole, priceOnly })
            {
                await _sales.ReceiveAsync(warehouse, goods, 100m, 1m);
            }
        }

        // October. Amounts that do not divide evenly, so a sum of rounded lines differs from a rounded sum.
        var (sold, soldLines) = await SellAsync(first, main, "2026-10-01", (product, "3", "19.99"), (other, "7", "0.33"), (service, "1", "50"));
        var (cheaper, cheaperLines) = await SellAsync(second, branch, "2026-10-31", (priceOnly, "4", "10"));

        // The products get other names, and one another unit: one name before "Widget" in the alphabet and one after it.
        await SqlAsync($"UPDATE catalog.products SET name = 'Alpha' WHERE id = '{product}'");
        await SqlAsync($"UPDATE catalog.products SET name = 'Zulu', unit_code = 'KGM' WHERE id = '{other}'");

        // November: sales, a return, a price change, a product sold and returned whole, a document worth nothing.
        await SellAsync(first, branch, "2026-11-02", (product, "2", "20.01"), (other, "1.5", "3.33"));
        var (whole, wholeLines) = await SellAsync(second, main, "2026-11-03", (returnedWhole, "5", "9.99"));
        await CreditAsync(whole, new { issueDate = "2026-11-04", lines = new[] { new { invoiceLineId = wholeLines[returnedWhole], quantity = "5" } } });
        await CreditAsync(sold, new { issueDate = "2026-11-04", lines = new[] { new { invoiceLineId = soldLines[product], quantity = "1" } } });
        await CreditAsync(cheaper, new { issueDate = "2026-11-05", kind = "price", lines = new[] { new { invoiceLineId = cheaperLines[priceOnly], newUnitPrice = "8.5" } } });
        var (free, _) = await SellAsync(first, main, "2026-11-06", (product, "1", "0"));
        await SellAsync(second, main, "2026-11-30", (product, "1", "20"));

        // Outside the period, and a draft inside it.
        await SellAsync(first, main, "2026-12-01", (product, "1", "1000"));
        var draft = await _sales.DraftAsync(first, main, product, 1m, 5000m, "2026-11-10");

        var all = await LinesAsync(null);
        Assert.Equal(13, all.Count);
        Assert.DoesNotContain(all, line => line.InvoiceId == draft);

        // Each filter by itself, then together.
        PostedTotalsQuery everything = new(October, EndOfNovember, PostedTotalsBy.Month);
        PostedTotalsQuery[] filters =
        [
            everything,
            everything with { CustomerId = first },
            everything with { ProductId = product },
            everything with { ProductId = priceOnly },
            everything with { WarehouseIds = [branch] },
            everything with { WarehouseIds = [main, branch] },
            everything with { CustomerId = second, ProductId = product, WarehouseIds = [main] },
            everything with { From = new DateOnly(2026, 10, 2), Until = new DateOnly(2026, 11, 29) },
            everything with { From = new DateOnly(2026, 11, 1) },
        ];
        foreach (var filter in filters)
        {
            foreach (var by in Enum.GetValues<PostedTotalsBy>())
            {
                var query = filter with { By = by };
                var expected = Expected(await LinesAsync(query), query);
                Assert.NotEmpty(expected);
                Assert.Equal(expected, Ordered(await TotalsAsync(_sales.Tenant, query)));
            }
        }

        // Written out, so the comparison above cannot be wrong on both sides.
        var months = await TotalsAsync(_sales.Tenant, everything with { ProductId = priceOnly });
        Assert.Equal(2, months.Count);
        var october = months.Single(row => row.Month == October);
        var november = months.Single(row => row.Month == new DateOnly(2026, 11, 1));
        Assert.Equal((true, 4m, 40m, 9.20m, 49.20m), (october.Counted, october.Quantity, october.Net, october.Vat, october.Gross));
        Assert.Equal((false, 0m, -6m, -1.38m, -7.38m), (november.Counted, november.Quantity, november.Net, november.Vat, november.Gross));

        // Sold and returned whole: nothing is left of it, and it did carry VAT.
        var gone = Assert.Single(await TotalsAsync(_sales.Tenant, everything with { By = PostedTotalsBy.Product, ProductId = returnedWhole }));
        Assert.Equal((true, 0m, 0m, 0m, 0m, true), (gone.Counted, gone.Quantity, gone.Net, gone.Vat, gone.Gross, gone.HasVat));

        // A renamed product carries its latest name in every row of it.
        var byProduct = await TotalsAsync(_sales.Tenant, everything with { By = PostedTotalsBy.Product });
        Assert.All(byProduct.Where(row => row.ProductId == product), row => Assert.Equal("Alpha", row.ProductName));
        Assert.All(byProduct.Where(row => row.ProductId == other), row => Assert.Equal("Zulu", row.ProductName));
        Assert.Contains(byProduct, row => row.ProductId == other && row.UnitCode == "KGM");
        Assert.Contains(byProduct, row => row.ProductId == other && row.UnitCode == "C62");

        // No shop is not every shop.
        Assert.Empty(await TotalsAsync(_sales.Tenant, everything with { WarehouseIds = [] }));

        // One net for each document, for the check against the ledger.
        var inPeriod = await LinesAsync(everything);
        var nets = await NetsAsync(_sales.Tenant);
        Assert.Equal(
            inPeriod
                .GroupBy(line => line.InvoiceId)
                .Select(document => new PostedNetInfo(
                    document.Key,
                    "PLN",
                    document.Sum(line => Signed(line, line.Net)),
                    document.Any(line => line.Gross != 0m)))
                .OrderBy(row => row.InvoiceId),
            nets.OrderBy(row => row.InvoiceId));
        Assert.Equal(free, Assert.Single(nets, row => !row.HasValue).InvoiceId);
        Assert.Equal(3, nets.Count(row => row.Net < 0m));

        // Another company sees nothing.
        Assert.Empty(await TotalsAsync(TenantId.New(), everything));
        Assert.Empty(await NetsAsync(TenantId.New()));
    }

    [Fact]
    public async Task A_product_renamed_between_two_sales_of_one_day_takes_the_name_the_lines_end_with()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 100m, 1m);
        foreach (var name in new[] { "One", "Two", "Three", "Four" })
        {
            await SqlAsync($"UPDATE catalog.products SET name = '{name}' WHERE id = '{product}'");
            await SellAsync(customer, warehouse, "2026-11-10", (product, "1", "10"));
        }

        PostedTotalsQuery query = new(October, EndOfNovember, PostedTotalsBy.Product);
        var lines = await LinesAsync(query);
        Assert.Equal(4, lines.Select(line => line.ProductName).Distinct().Count());

        var totals = await TotalsAsync(_sales.Tenant, query);
        Assert.All(totals, row => Assert.Equal(lines[^1].ProductName, row.ProductName));
        Assert.Equal(40m, totals.Sum(row => row.Net));
    }

    private static decimal Signed(PostedLineInfo line, decimal amount) =>
        line.Kind == SalesDocumentKinds.CreditNote ? -amount : amount;

    private static List<PostedTotalInfo> Expected(IReadOnlyList<PostedLineInfo> lines, PostedTotalsQuery query)
    {
        var kept = lines
            .Where(line => query.CustomerId is not { } customer || line.CustomerId == customer)
            .Where(line => query.ProductId is not { } product || line.ProductId == product)
            .ToList();
        var byProduct = query.By == PostedTotalsBy.Product;
        var names = kept.GroupBy(line => line.ProductId).ToDictionary(group => group.Key, group => group.Last().ProductName);
        return Ordered(kept
            .GroupBy(line => (
                Month: query.By == PostedTotalsBy.Month ? new DateOnly(line.IssueDate.Year, line.IssueDate.Month, 1) : (DateOnly?)null,
                Customer: query.By == PostedTotalsBy.Customer ? line.CustomerId : (Guid?)null,
                Product: byProduct ? line.ProductId : (Guid?)null,
                // The database gives a row for each name a product was sold under.
                Name: byProduct ? line.ProductName : null,
                line.Currency,
                line.UnitCode,
                Counted: line.Quantity != 0m))
            .Select(group => new PostedTotalInfo(
                group.Key.Month,
                group.Key.Customer,
                group.Key.Product,
                group.Key.Product is { } product ? names[product] : null,
                group.Key.Currency,
                group.Key.UnitCode,
                group.Key.Counted,
                group.Sum(line => Signed(line, line.Quantity)),
                group.Sum(line => Signed(line, line.Net)),
                group.Sum(line => Signed(line, line.Vat)),
                group.Sum(line => Signed(line, line.Gross)),
                group.Any(line => line.Vat != 0m))));
    }

    private static List<PostedTotalInfo> Ordered(IEnumerable<PostedTotalInfo> rows) =>
    [
        .. rows
            .OrderBy(row => row.Month)
            .ThenBy(row => row.CustomerId)
            .ThenBy(row => row.ProductId)
            .ThenBy(row => row.UnitCode, StringComparer.Ordinal)
            .ThenBy(row => row.Counted)
            .ThenBy(row => row.Quantity)
            .ThenBy(row => row.Net),
    ];

    private async Task<TAnswer> AskAsync<TAnswer>(TenantId tenant, Func<ISalesInvoiceQuery, Task<TAnswer>> ask)
    {
        await using var scope = _sales.Handler.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = tenant;
        return await ask(scope.ServiceProvider.GetRequiredService<ISalesInvoiceQuery>());
    }

    private Task<IReadOnlyList<PostedLineInfo>> LinesAsync(PostedTotalsQuery? query) =>
        AskAsync(_sales.Tenant, sales => sales.PostedLinesAsync(query?.From, query?.Until, query?.WarehouseIds, Ct));

    private Task<IReadOnlyList<PostedTotalInfo>> TotalsAsync(TenantId tenant, PostedTotalsQuery query) =>
        AskAsync(tenant, sales => sales.PostedTotalsAsync(query, Ct));

    private Task<IReadOnlyList<PostedNetInfo>> NetsAsync(TenantId tenant) =>
        AskAsync(tenant, sales => sales.PostedNetsAsync(October, EndOfNovember, Ct));

    private Task SqlAsync(string sql) => PostgresServer.ExecuteAsync(postgres.MigrationsConnectionString, sql);

    private async Task<(Guid Invoice, Dictionary<Guid, Guid> Lines)> SellAsync(
        Guid customer,
        Guid warehouse,
        string issueDate,
        params (Guid Product, string Quantity, string UnitPrice)[] lines)
    {
        var drafted = await _sales.PostJsonAsync(
            "/api/sales/invoices",
            new
            {
                customerId = customer,
                issueDate,
                warehouseId = warehouse,
                lines = lines.Select(line => new { productId = line.Product, quantity = line.Quantity, unitPrice = line.UnitPrice, discountPercent = "0" }),
            });
        Assert.True(drafted.StatusCode == HttpStatusCode.Created, await drafted.Content.ReadAsStringAsync(Ct));
        var invoice = (await drafted.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var posted = await _sales.PostAndReadAsync(invoice);
        return (invoice, posted.GetProperty("lines").EnumerateArray().ToDictionary(
            line => line.GetProperty("productId").GetGuid(),
            line => line.GetProperty("id").GetGuid()));
    }

    private async Task CreditAsync(Guid invoice, object body)
    {
        var response = await _sales.PostJsonAsync($"/api/sales/invoices/{invoice}/credit-notes", body);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        await _sales.PostAndReadAsync((await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid());
    }
}
