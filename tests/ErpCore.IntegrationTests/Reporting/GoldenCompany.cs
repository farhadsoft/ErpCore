using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.SharedKernel;

namespace ErpCore.IntegrationTests.Reporting;

/// <summary>
/// The reports' golden company, seeded once per test class: two customers (one named like a spreadsheet formula, so the export's
/// injection guard is exercised by real data), a goods and a service product, receipts at two costs (moving average 1.10), an issue, a
/// posted invoice with two rates, one unit credited back, and a partial payment dated before the credit. Every figure in the tests is
/// hand-computed from this list:
///
/// stock: 10x1.00 + 5x1.30 = 16.50 at 15; issue 7 at 1.1000 = 7.70; invoice issue 3 at 1.1000 = 3.30; credit returns 1 at 1.1000 = 1.10
///        so 6 left worth 6.60, which is also the ledger's inventory balance.
/// invoice: 3 x 20.00 at 23% (60.00 / 13.80) + 1 x 10.00 at 8% (10.00 / 0.80) = 70.00 / 14.60 / 84.60.
/// credit: one unit of the goods line = 20.00 / 4.60 / 24.60, dated in February.
/// payment: 30.00 bank on 2026-02-05, so the invoice owes 30.00 at 2026-02-20, six days past its due date.
/// </summary>
public sealed class GoldenCompany : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    private BffHarness? _host;

    internal SalesHarness Sales { get; private set; } = null!;

    public ReportData Data { get; private set; } = null!;

    public async ValueTask EnsureAsync(PostgresFixture postgres)
    {
        await _gate.WaitAsync(TestContext.Current.CancellationToken);
        try
        {
            if (_host is not null)
            {
                return;
            }

            var host = new BffHarness(postgres);
            await host.InitializeAsync();
            var sales = SalesHarness.OnHost(host, "reports");
            await sales.InitializeAsync();
            Data = await SeedAsync(sales);
            Sales = sales;
            _host = host;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.DisposeAsync();
        }
    }

    /// <summary>A fresh company on the same shared host, for a Fact that needs a company of its own (isolation, credit balances).</summary>
    internal async Task<SalesHarness> OpenCompanyAsync(PostgresFixture postgres, string prefix)
    {
        await EnsureAsync(postgres);
        var sales = SalesHarness.OnHost(_host!, prefix);
        await sales.InitializeAsync();
        return sales;
    }

    private static async Task<ReportData> SeedAsync(SalesHarness sales)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var warehouse = await sales.CreateWarehouseAsync();
        var goods = await sales.CreateProductAsync("P-1", vatRate: "23");
        var service = await sales.CreateProductAsync("S-1", kind: "service", vatRate: "8");
        // A product whose only stock arrived at zero cost: on hand, worth nothing, and it must still be on the report.
        var free = await sales.CreateProductAsync("P-FREE", vatRate: "23");

        // The buyer's name is a formula on purpose: the export must carry it as text.
        var customer = await CreateCustomerAsync(sales, "=cmd Sp. z o.o.", "1111111111");
        var other = await CreateCustomerAsync(sales, "Beta Ltd", "5252248481");

        await sales.TrackedAsync(() => sales.ReceiveAsync(warehouse, goods, 10m, 1.00m));
        await sales.TrackedAsync(() => sales.ReceiveAsync(warehouse, goods, 5m, 1.30m));
        await sales.TrackedAsync(() => IssueAsync(sales, warehouse, goods, 7m));

        var invoice = await DraftAsync(sales, warehouse, customer, goods, service);
        await sales.TrackedAsync(async () =>
            Assert.Equal(HttpStatusCode.OK, (await sales.PostAsync(invoice.Id)).StatusCode));

        var credit = await CreditAsync(sales, invoice);
        await sales.TrackedAsync(async () =>
            Assert.Equal(HttpStatusCode.OK, (await sales.PostAsync(credit)).StatusCode));

        await sales.TrackedAsync(async () => Assert.Equal(
            HttpStatusCode.Created,
            (await PayAsync(sales, invoice.Id, new DateOnly(2026, 2, 5), 30m)).StatusCode));

        // One unit at no cost, after every costed movement so it changes no average: the ledger's stock rule posts nothing for a
        // zero-value movement, and it must never count as a posting in flight. The product holding only this unit is worth nothing and
        // must still appear on the stock report.
        await sales.TrackedAsync(() => sales.ReceiveAsync(warehouse, free, 1m, 0m));

        // The overpayment the plan's golden case asks for: refused, and the invoice is unchanged.
        var tooMuch = await sales.PostJsonAsync(
            "/api/payments/payments",
            new { invoiceId = invoice.Id, paymentDate = "2026-02-06", method = "bank", amount = "1000.00" });
        Assert.Equal(HttpStatusCode.Conflict, tooMuch.StatusCode);
        Assert.Equal(
            "payments.exceeds_outstanding",
            JsonDocument.Parse(await tooMuch.Content.ReadAsStringAsync(cancellationToken)).RootElement.GetProperty("code").GetString());

        return new ReportData(
            warehouse,
            customer,
            other,
            goods,
            service,
            free,
            invoice.Id,
            invoice.GoodsLineId,
            credit,
            CompanyTime.Today(DateTimeOffset.UtcNow, "Europe/Warsaw"));
    }

    private static async Task<Guid> CreateCustomerAsync(SalesHarness sales, string name, string taxId)
    {
        var response = await BffHarness.PostJsonAsync(
            sales.Client,
            "/api/metadata/records/customer",
            new
            {
                data = new Dictionary<string, object?>
                {
                    ["name"] = name,
                    ["kind"] = "legal",
                    ["country"] = "PL",
                    ["taxId"] = taxId,
                },
            });
        Assert.True(
            response.StatusCode == HttpStatusCode.Created,
            $"the customer was refused: {await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)}");
        return (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken))
            .GetProperty("id")
            .GetGuid();
    }

    private static async Task<InvoiceDraft> DraftAsync(
        SalesHarness sales,
        Guid warehouse,
        Guid customer,
        Guid goods,
        Guid service)
    {
        var response = await BffHarness.PostJsonAsync(
            sales.Client,
            "/api/sales/invoices",
            new
            {
                customerId = customer,
                issueDate = "2026-01-31",
                saleDate = "2026-01-31",
                dueDate = "2026-02-14",
                warehouseId = warehouse,
                lines = new[]
                {
                    new { productId = goods, quantity = "3", unitPrice = "20.00", discountPercent = "0" },
                    new { productId = service, quantity = "1", unitPrice = "10.00", discountPercent = "0" },
                },
            });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var invoice = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        var goodsLine = invoice.GetProperty("lines").EnumerateArray()
            .First(line => line.GetProperty("productId").GetGuid() == goods)
            .GetProperty("id")
            .GetGuid();
        return new InvoiceDraft(invoice.GetProperty("id").GetGuid(), goodsLine);
    }

    private static async Task<Guid> CreditAsync(SalesHarness sales, InvoiceDraft invoice)
    {
        var response = await BffHarness.PostJsonAsync(
            sales.Client,
            $"/api/sales/invoices/{invoice.Id}/credit-notes",
            new { issueDate = "2026-02-10", lines = new[] { new { invoiceLineId = invoice.GoodsLineId, quantity = "1" } } });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> PayAsync(SalesHarness sales, Guid invoice, DateOnly date, decimal amount) =>
        BffHarness.PostJsonAsync(
            sales.Client,
            "/api/payments/payments",
            new
            {
                invoiceId = invoice,
                paymentDate = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                method = "bank",
                amount = SalesHarness.Text(amount),
            });

    private static Task<HttpResponseMessage> IssueAsync(SalesHarness sales, Guid warehouse, Guid product, decimal quantity) =>
        BffHarness.PostJsonAsync(
            sales.Client,
            "/api/inventory/issues",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = SalesHarness.Text(quantity) } } });

    private sealed record InvoiceDraft(Guid Id, Guid GoodsLineId);
}

/// <summary>The ids a report test names, and the day the fixtures seeded on (stock movements are stamped with it).</summary>
public sealed record ReportData(
    Guid Warehouse,
    Guid Customer,
    Guid OtherCustomer,
    Guid Goods,
    Guid Service,
    Guid FreeProduct,
    Guid Invoice,
    Guid GoodsLine,
    Guid CreditNote,
    DateOnly SeededOn);
