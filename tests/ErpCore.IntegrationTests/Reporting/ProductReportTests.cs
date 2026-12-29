using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using ErpCore.Infrastructure.Tenancy;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Reporting;

/// <summary>
/// Sales by product and Income by product (ERPCO-601) over the API: real documents, stored costs, price lists and the ledger. One host
/// per class, one company per Fact.
/// </summary>
public sealed class ProductReportTests(PostgresFixture postgres, SharedHost shared)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<SharedHost>
{
    private const string October = "from=2026-10-01&to=2026-10-31";

    private const string November = "from=2026-11-01&to=2026-11-30";

    private const string Both = "from=2026-10-01&to=2026-11-30";

    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = SalesHarness.OnHost(await shared.EnsureStartedAsync(postgres), "product-reports");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task Income_is_the_sales_less_the_stored_cost_of_the_documents_in_their_own_periods()
    {
        var shop = await _sales.CreateWarehouseAsync("MAIN");
        var branch = await _sales.CreateWarehouseAsync("BRANCH");
        var customer = await _sales.CreateCustomerAsync();
        var product = await ProductAsync("P-1", "Çay");
        JsonElement sold = default, soldLater = default, returned = default;
        await _sales.TrackedAsync(async () =>
        {
            // 3000 x 0.3333 and 1 x 0.10 make an average of 0.3332: unit cost x quantity is not the stored cost.
            await _sales.ReceiveAsync(shop, product, 3000m, 0.3333m);
            await _sales.ReceiveAsync(shop, product, 1m, 0.10m);
            await _sales.ReceiveAsync(branch, product, 10m, 2m);
            sold = await SellAsync(customer, shop, "2026-10-05", (product, 3001m, 1m));
            soldLater = await SellAsync(customer, branch, "2026-10-06", (product, 4m, 5m));
            returned = await CreditAsync(sold, new { issueDate = "2026-11-04", lines = new[] { new { invoiceLineId = LineOf(sold), quantity = "500" } } });
            await CreditAsync(sold, new { issueDate = "2026-11-05", kind = "price", lines = new[] { new { invoiceLineId = LineOf(sold), newUnitPrice = "0.9" } } });
            // Goods that left without a sale are no part of the income, and no ledger difference.
            var writeOff = await _sales.PostJsonAsync(
                "/api/inventory/issues", new { warehouseId = branch, lines = new[] { new { productId = product, quantity = "1" } } });
            Assert.Equal(HttpStatusCode.Created, writeOff.StatusCode);
        });
        var (soldCost, laterCost, returnedCost) = (Amount(sold, "cost"), Amount(soldLater, "cost"), Amount(returned, "cost"));
        Assert.Equal(1000.00m, soldCost);

        var october = await JsonAsync($"income-by-product?{October}");
        var row = Assert.Single(october.GetProperty("rows").EnumerateArray());
        Assert.Equal(("Çay", "P-1", "C62"), (Text(row, "name"), Text(row, "code"), Text(row, "unit")));
        Assert.Equal((3005m, 3021m, soldCost + laterCost), (Amount(row, "quantity"), Amount(row, "sales"), Amount(row, "cost")));
        Assert.Equal(3021m - soldCost - laterCost, Amount(row, "income"));

        // The return and the price reduction are November's; the second moved no goods.
        var november = await JsonAsync($"income-by-product?{November}");
        var totals = november.GetProperty("totals");
        Assert.Equal((-500m, -returnedCost), (Amount(totals, "quantity"), Amount(totals, "cost")));
        Assert.Equal(Amount(totals, "sales") + returnedCost, Amount(totals, "income"));

        var whole = await JsonAsync($"income-by-product?{Both}");
        Assert.Equal(soldCost + laterCost - returnedCost, Amount(whole.GetProperty("totals"), "cost"));
        foreach (var report in new[] { whole, await JsonAsync($"sales-by-product?{Both}") })
        {
            var check = report.GetProperty("reconciliation");
            Assert.True(check.GetProperty("matches").GetBoolean(), check.ToString());
            Assert.Equal(0, check.GetProperty("pendingPostings").GetInt32());
        }

        // One shop: its own sales and cost, and no company-wide check beside them.
        var one = await JsonAsync($"income-by-product?{Both}&warehouseId={branch}");
        Assert.Equal((20m, laterCost), (Amount(one.GetProperty("totals"), "sales"), Amount(one.GetProperty("totals"), "cost")));
        Assert.Equal(JsonValueKind.Null, one.GetProperty("reconciliation").ValueKind);
        Assert.Equal(20m, Amount((await JsonAsync($"sales-by-product?{Both}&warehouseId={branch}")).GetProperty("totals"), "net"));

        await using var stranger = SalesHarness.OnHost(_sales.Handler, "product-reports-other");
        await stranger.InitializeAsync();
        foreach (var path in new[] { $"sales-by-product?{Both}", $"income-by-product?{Both}", $"income-by-product?{Both}&warehouseId={branch}" })
        {
            Assert.Empty((await JsonAsync(path, stranger.Client)).GetProperty("rows").EnumerateArray());
        }
    }

    [Fact]
    public async Task At_a_list_price_each_sale_has_the_price_of_its_day_and_the_files_equal_the_screen()
    {
        var shop = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var tea = await ProductAsync("P-1", "Çay");
        var coffee = await ProductAsync("P-2", "Qəhvə");
        var delivery = await ProductAsync("S-1", "Çatdırılma", "service");
        var (sale, cost) = (await ListIdAsync("sale"), await ListIdAsync("cost"));
        await SetPriceAsync(sale, tea, "1.0050", "2026-01-01");
        await SetPriceAsync(sale, tea, "2.0050", "2026-10-10");
        await SetPriceAsync(sale, coffee, "3", "2026-10-10");
        await SetPriceAsync(cost, tea, "0.5", "2026-01-01");
        await _sales.ReceiveAsync(shop, tea, 100m, 1m);
        await _sales.ReceiveAsync(shop, coffee, 100m, 1m);

        var early = await SellAsync(customer, shop, "2026-10-02", (tea, 1m, 10m), (delivery, 1m, 7m));
        await SellAsync(customer, shop, "2026-10-03", (coffee, 1m, 20m));
        await SellAsync(customer, shop, "2026-10-20", (tea, 1m, 10m), (coffee, 1m, 20m));
        var earlyTea = early.GetProperty("lines").EnumerateArray().Single(line => line.GetProperty("productId").GetGuid() == tea).GetProperty("id").GetGuid();
        // Sold at 1.01 and returned after the price rose: it goes back at 1.01.
        await CreditAsync(early, new { issueDate = "2026-10-25", lines = new[] { new { invoiceLineId = earlyTea, quantity = "1" } } });

        var view = await JsonAsync($"income-by-product?{October}&priceListId={sale}");
        var rows = view.GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(["Çatdırılma", "Çay", "Qəhvə"], rows.Select(row => Text(row, "name")));
        Assert.Equal(JsonValueKind.Null, rows[0].GetProperty("cost").ValueKind);
        Assert.Equal(7m, Amount(rows[0], "income"));
        Assert.Equal((10m, 2.01m, 7.99m), (Amount(rows[1], "sales"), Amount(rows[1], "cost"), Amount(rows[1], "income")));
        // Coffee had no price for its first sale: the whole row is left out, once.
        Assert.True(rows[2].GetProperty("noPrice").GetBoolean());
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null), (rows[2].GetProperty("cost").ValueKind, rows[2].GetProperty("income").ValueKind));
        var totals = view.GetProperty("totals");
        Assert.Equal((57m, 2.01m, 14.99m), (Amount(totals, "sales"), Amount(totals, "cost"), Amount(totals, "income")));
        Assert.Equal((1, 40m), (totals.GetProperty("noPriceProducts").GetInt32(), Amount(totals, "leftOutSales")));
        var lists = await _sales.Client.GetFromJsonAsync<JsonElement>("/api/catalog/price-lists", Ct);
        Assert.Equal(Text(lists.EnumerateArray().Single(list => list.GetProperty("id").GetGuid() == sale), "name"), Text(view, "priceListName"));

        string[][] expected =
        [
            .. rows.Append(totals).Select(row => new[]
            {
                Number(row, "sales"),
                row.TryGetProperty("noPrice", out var none) && none.GetBoolean() ? "No price" : Number(row, "cost"),
                row.TryGetProperty("noPrice", out none) && none.GetBoolean() ? "No price" : Number(row, "income"),
            }),
            [Number(totals, "leftOutSales"), string.Empty, string.Empty],
        ];
        var export = $"income-by-product/export?{October}&priceListId={sale}";
        Assert.Equal(expected, (await CsvAsync(export))[1..].Select(line => line[4..]));
        Assert.Equal(expected, (await XlsxAsync(export))[1..].Select(line => line[4..]));
        Assert.Equal($"Cost (at {Text(view, "priceListName")})", (await CsvAsync(export))[0][5]);

        var atCostList = await JsonAsync($"income-by-product?{October}&priceListId={cost}");
        Assert.Equal(0.5m, Amount(atCostList.GetProperty("rows").EnumerateArray().Single(row => Text(row, "name") == "Çay"), "cost"));

        await using var stranger = SalesHarness.OnHost(_sales.Handler, "product-reports-list");
        await stranger.InitializeAsync();
        foreach (var foreign in new[] { sale, cost, Guid.NewGuid() })
        {
            var refused = await stranger.Client.GetAsync($"/api/reporting/income-by-product?{October}&priceListId={foreign}", Ct);
            Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
            Assert.Equal("reporting.price_list_not_found", await SalesHarness.CodeOf(refused));
        }
    }

    [Fact]
    public async Task A_result_of_more_than_a_page_has_the_totals_of_its_file_with_and_without_a_search()
    {
        const int Products = 105;
        var shop = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var sale = await ListIdAsync("sale");
        string[] names = ["Şam", "Süd", "Ələk", "Et", "Çay", "Cib"];
        var ids = new List<Guid>();
        for (var index = 0; index < Products; index++)
        {
            ids.Add(await ProductAsync($"X-{index}", names[index % names.Length]));
        }

        var priced = ids[7];
        await SetPriceAsync(sale, priced, "4", "2026-01-01");
        var received = await _sales.PostJsonAsync(
            "/api/inventory/receipts",
            new { warehouseId = shop, documentDate = "2026-01-01", lines = ids.Select(id => new { productId = id, quantity = "5", unitCost = "1" }) });
        Assert.Equal(HttpStatusCode.Created, received.StatusCode);
        await SellAsync(customer, shop, "2026-10-05", [.. ids.Select((id, index) => (id, 1m, 10m + index))]);

        foreach (var (search, count) in new[] { (string.Empty, Products), ("&search=x-", Products), ("&search=%C3%A7ay", 17) })
        {
            var path = $"income-by-product?{October}&priceListId={sale}{search}";
            var first = await JsonAsync(path);
            var rows = first.GetProperty("rows").EnumerateArray().ToList();
            Assert.Equal(Math.Min(count, 100), rows.Count);
            Assert.Equal(count, first.GetProperty("rowCount").GetInt32());
            if (count > 100)
            {
                var next = await JsonAsync($"{path}&cursor={Text(first, "nextCursor")}");
                Assert.Equal(first.GetProperty("totals").ToString(), next.GetProperty("totals").ToString());
                Assert.Equal(JsonValueKind.Null, next.GetProperty("nextCursor").ValueKind);
                rows.AddRange(next.GetProperty("rows").EnumerateArray());
            }

            Assert.Equal(count, rows.Select(row => row.GetProperty("productId").GetGuid()).Distinct().Count());
            var file = await CsvAsync($"income-by-product/export?{October}&priceListId={sale}{search}");
            Assert.Equal(rows.Select(row => Text(row, "code")), file[1..^2].Select(line => line[1]));
            var totals = first.GetProperty("totals");
            Assert.Equal([Number(totals, "sales"), Number(totals, "cost"), Number(totals, "income")], file[^2][4..]);
            Assert.Equal(Number(totals, "leftOutSales"), file[^1][4]);
            var leftOut = file[1..^2].Where(line => line[5] == "No price").ToList();
            Assert.Equal(totals.GetProperty("noPriceProducts").GetInt32(), leftOut.Count);
            Assert.Equal(Amount(totals, "leftOutSales"), leftOut.Sum(line => decimal.Parse(line[4], CultureInfo.InvariantCulture)));
        }
    }

    [Fact]
    public async Task A_company_without_vat_gets_no_vat_on_the_screen_or_in_the_file()
    {
        await using (var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _sales.Tenant, Ct))
        {
            await TestDatabase.ExecuteAsync(
                app,
                $"INSERT INTO sales.vat_statuses (id, tenant_id, effective_from, is_vat_payer, recorded_at, recorded_by) VALUES ('{Guid.CreateVersion7()}', '{_sales.Tenant.Value}', '2026-01-01', false, now(), NULL)",
                Ct);
        }

        var shop = await _sales.CreateWarehouseAsync();
        var product = await ProductAsync("P-1", "Çay");
        await _sales.ReceiveAsync(shop, product, 5m, 1m);
        await SellAsync(await _sales.CreateCustomerAsync(), shop, "2026-10-05", (product, 2m, 10m));

        var view = await JsonAsync($"sales-by-product?{October}");
        Assert.False(view.GetProperty("showVat").GetBoolean());
        var totals = view.GetProperty("totals");
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null, 20m), (totals.GetProperty("net").ValueKind, totals.GetProperty("vat").ValueKind, Amount(totals, "gross")));
        var file = await CsvAsync($"sales-by-product/export?{October}");
        Assert.Equal(["Product", "Code", "Unit", "Quantity", "Amount"], file[0]);
        Assert.All(file, row => Assert.Equal(5, row.Length));
        Assert.Equal("20.00", file[^1][^1]);
    }

    /// <summary>A services-only draft may have lost its shop by the time it is posted: it is in the company's report and in no shop's.</summary>
    [Fact]
    public async Task An_invoice_without_a_shop_is_in_the_report_and_out_of_every_shops()
    {
        var shop = await _sales.CreateWarehouseAsync();
        var service = await ProductAsync("S-1", "Çatdırılma", "service");
        var draft = await _sales.DraftAsync(await _sales.CreateCustomerAsync(), shop, service, 1m, 30m, "2026-10-05");
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            Assert.Equal(1, await TestDatabase.ExecuteAsync(owner, $"UPDATE sales.invoices SET warehouse_id = '{Guid.Empty}' WHERE id = '{draft}'", Ct));
        }

        await _sales.PostAndReadAsync(draft);

        await using var scope = _sales.Handler.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = _sales.Tenant;
        var line = Assert.Single(await scope.ServiceProvider.GetRequiredService<ISalesInvoiceQuery>().PostedLinesAsync(null, null, null, Ct));
        Assert.Null(line.WarehouseId);
        Assert.Equal("service", line.ProductKind);

        Assert.Single((await JsonAsync($"income-by-product?{October}")).GetProperty("rows").EnumerateArray());
        Assert.Empty((await JsonAsync($"income-by-product?{October}&warehouseId={shop}")).GetProperty("rows").EnumerateArray());
    }

    /// <summary>At 23:30 UTC on the last day of May it is already June in Warsaw, and the report's own period is June's.</summary>
    [Fact]
    public async Task Without_dates_the_period_is_the_companys_month_not_utcs()
    {
        var year = DateTime.UtcNow.Year + 1;
        await using var host = new BffHarness(postgres, now: new DateTimeOffset(year, 5, 31, 23, 30, 0, TimeSpan.Zero));
        await host.InitializeAsync();
        await using var company = SalesHarness.OnHost(host, "product-reports-night");
        await company.InitializeAsync();

        foreach (var report in new[] { "sales-by-product", "income-by-product" })
        {
            var view = await JsonAsync(report, company.Client);
            Assert.Equal(($"{year}-06-01", $"{year}-06-01"), (Text(view, "from"), Text(view, "to")));
        }
    }

    private async Task<JsonElement> JsonAsync(string path, HttpClient? browser = null)
    {
        using var response = await (browser ?? _sales.Client).GetAsync($"/api/reporting/{path}", Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private async Task<string[][]> CsvAsync(string path) =>
    [
        .. (await _sales.Client.GetStringAsync($"/api/reporting/{path}&format=csv", Ct)).TrimStart('\uFEFF').Trim()
            .Split('\n', StringSplitOptions.TrimEntries)
            .Select(line => line.Split(',')),
    ];

    /// <summary>The cells as a CSV would write them, read from the numbers of the workbook.</summary>
    private async Task<string[][]> XlsxAsync(string path)
    {
        using var file = new MemoryStream(await _sales.Client.GetByteArrayAsync($"/api/reporting/{path}&format=xlsx", Ct));
        using var workbook = new XLWorkbook(file);
        return
        [
            .. workbook.Worksheet(1).RowsUsed().Select(row => row.Cells(1, 7)
                .Select(cell => cell.DataType == XLDataType.Number
                    ? cell.GetValue<decimal>().ToString("0.00", CultureInfo.InvariantCulture)
                    : cell.GetString())
                .ToArray()),
        ];
    }

    private static string Text(JsonElement holder, string name) => holder.GetProperty(name).GetString()!;

    private static decimal Amount(JsonElement holder, string name) => SalesHarness.Amount(holder.GetProperty(name));

    /// <summary>The amount as a file writes it; empty where the screen has none.</summary>
    private static string Number(JsonElement holder, string name) =>
        holder.GetProperty(name).ValueKind == JsonValueKind.Null ? string.Empty : Amount(holder, name).ToString("0.00", CultureInfo.InvariantCulture);

    private static Guid LineOf(JsonElement document) => document.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();

    private async Task<Guid> ProductAsync(string code, string name, string kind = "goods")
    {
        var data = new { code, name, kind, unit = "C62", vatRate = "23", isActive = true };
        var response = await _sales.PostJsonAsync("/api/metadata/records/product", new { data });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<JsonElement> SellAsync(
        Guid customer, Guid shop, string issueDate, params (Guid Product, decimal Quantity, decimal Price)[] lines)
    {
        var response = await _sales.PostJsonAsync(
            "/api/sales/invoices",
            new
            {
                customerId = customer,
                issueDate,
                warehouseId = shop,
                lines = lines.Select(line => new
                {
                    productId = line.Product,
                    quantity = SalesHarness.Text(line.Quantity),
                    unitPrice = SalesHarness.Text(line.Price),
                    discountPercent = "0",
                }),
            });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await _sales.PostAndReadAsync((await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid());
    }

    private async Task<JsonElement> CreditAsync(JsonElement invoice, object body)
    {
        var response = await _sales.PostJsonAsync($"/api/sales/invoices/{invoice.GetProperty("id").GetGuid()}/credit-notes", body);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await _sales.PostAndReadAsync((await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid());
    }

    /// <summary>A standard list by its kind: its name depends on the company's country.</summary>
    private async Task<Guid> ListIdAsync(string kind)
    {
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _sales.Tenant, Ct);
        return Guid.Parse(Assert.Single(await TestDatabase.StringsAsync(app, $"SELECT id::text FROM catalog.price_lists WHERE standard_kind = '{kind}'", Ct)));
    }

    private async Task SetPriceAsync(Guid list, Guid product, string unitPrice, string validFrom)
    {
        await _sales.PutJsonAsync("/api/catalog/price-settings", new { allowPastDates = true });
        var response = await _sales.PutJsonAsync($"/api/catalog/price-lists/{list}/items", new { productId = product, unitPrice, validFrom });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
    }
}
