using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Payments;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// One host per counter sale test class. Its clock stands at 20:30 UTC of tomorrow, when Baku already has the next day, and a Fact may
/// make the payment fail after its row was written, which no request can bring about.
/// </summary>
public sealed class CounterSaleHost : IAsyncDisposable
{
    private BffHarness? _harness;

    internal BffHarness Harness => _harness ?? throw new InvalidOperationException("The host has not been started.");

    /// <summary>The payment is recorded and then answers with a refusal.</summary>
    internal bool PaymentFails { get; set; }

    internal async ValueTask EnsureStartedAsync(PostgresFixture postgres)
    {
        PaymentFails = false;
        if (_harness is not null)
        {
            return;
        }

        var day = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1);
        var harness = new BffHarness(
            postgres,
            configureServices: Decorate,
            now: new DateTimeOffset(day.ToDateTime(new TimeOnly(20, 30)), TimeSpan.Zero));
        await harness.InitializeAsync();
        _harness = harness;
    }

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }

    private void Decorate(IServiceCollection services)
    {
        var real = services.Single(service => service.ServiceType == typeof(IPaymentRecording)).ImplementationType!;
        services.AddScoped<IPaymentRecording>(provider =>
            new Decorated((IPaymentRecording)ActivatorUtilities.CreateInstance(provider, real), this));
    }

    private sealed class Decorated(IPaymentRecording real, CounterSaleHost host) : IPaymentRecording
    {
        public async Task<Result<PaymentRecorded>> RecordAsync(InvoicePayment payment, DbTransaction transaction, CancellationToken cancellationToken)
        {
            var recorded = await real.RecordAsync(payment, transaction, cancellationToken);
            Assert.True(recorded.IsSuccess || !host.PaymentFails, "The payment was refused before it was written.");
            return host.PaymentFails ? Result.Failure<PaymentRecorded>(new Error("payments.exceeds_outstanding", "Fails after the row.")) : recorded;
        }
    }
}

/// <summary>
/// An Azerbaijani company that pays no VAT, with a shop, its retail buyer, a named customer and a product at 25.00, so 4 pieces are 100.00.
/// </summary>
internal sealed class CounterSaleCompany : IAsyncDisposable
{
    private CounterSaleCompany(SalesHarness sales) => Sales = sales;

    public SalesHarness Sales { get; }

    public Guid Shop { get; private set; }

    public Guid Buyer { get; private set; }

    public Guid Customer { get; private set; }

    public Guid Product { get; private set; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<CounterSaleCompany> OpenAsync(CounterSaleHost host, string prefix)
    {
        var company = new CounterSaleCompany(SalesHarness.OnHost(host.Harness, prefix, "AZ", "AZN"));
        await company.Sales.InitializeAsync();
        company.Shop = await company.Sales.CreateWarehouseAsync();
        company.Buyer = Id(await company.OfferAsync(company.Shop, true));
        company.Customer = await company.Sales.CreateCustomerAsync();
        company.Product = await company.Sales.CreateProductAsync(vatRate: "18");
        // Opening stock, not a receipt: the goods are there for a sale dated earlier (GH #889), and nothing holds the money start date.
        var opened = await company.Sales.PostJsonAsync(
            "/api/inventory/opening-stock",
            new
            {
                warehouseId = company.Shop,
                asOf = company.Sales.TodayPlus(-30),
                lines = new[] { new { productId = company.Product, quantity = "100", unitCost = "10" } },
            });
        Assert.True(opened.StatusCode == HttpStatusCode.Created, await opened.Content.ReadAsStringAsync(Ct));
        await company.Sales.StopVatAsync("2026-01-01");
        return company;
    }

    public ValueTask DisposeAsync() => Sales.DisposeAsync();

    public async Task<JsonElement> OfferAsync(Guid shop, bool offered)
    {
        var response = await Sales.PutJsonAsync($"/api/parties/retail-buyers/{shop}", new { offered });
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    /// <summary>A draft for the retail buyer, 4 pieces at 25.00 today unless said otherwise.</summary>
    public Task<Guid> DraftAsync(decimal quantity = 4m, decimal price = 25m, string? date = null, Guid? customer = null, Guid? shop = null) =>
        Sales.DraftAsync(customer ?? Buyer, shop ?? Shop, Product, quantity, price, date ?? Sales.Today);

    public Task<HttpResponseMessage> PayAndPostAsync(
        Guid invoice, string amount, string method = "cash", string? date = null, string? key = null, HttpClient? browser = null) =>
        PostAsync(invoice, new { payment = new { method, amount, date } }, key, browser);

    public Task<HttpResponseMessage> PostAsync(Guid invoice, object body, string? key = null, HttpClient? browser = null) =>
        BffHarness.PostJsonAsync(
            browser ?? Sales.Client,
            $"/api/sales/invoices/{invoice}/post",
            body,
            new Dictionary<string, string> { ["Idempotency-Key"] = key ?? Guid.NewGuid().ToString("N") });

    /// <summary>Posts and pays, and waits until every message of it was handled.</summary>
    public Task SoldAsync(Guid invoice, string amount, string method = "cash", string? date = null) =>
        Sales.TrackedAsync(async () => await OkAsync(PayAndPostAsync(invoice, amount, method, date)));

    /// <summary>The ordinary payment route.</summary>
    public Task<HttpResponseMessage> PayAsync(Guid invoice, string amount) =>
        Sales.PostJsonAsync("/api/payments/payments", new { invoiceId = invoice, amount, method = "cash", paymentDate = Sales.Today });

    public Task<HttpResponseMessage> UndoAsync(Guid payment) =>
        Sales.PostJsonAsync($"/api/payments/payments/{payment}/reverse", new { date = Sales.Today, reason = "Typed twice" });

    public async Task<JsonElement> ReadAsync(string path)
    {
        var response = await Sales.Client.GetAsync(path, Ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    public Task<JsonElement> InvoiceAsync(Guid invoice) => ReadAsync($"/api/sales/invoices/{invoice}");

    public async Task<List<JsonElement>> PaymentsAsync(Guid invoice) =>
        [.. (await ReadAsync($"/api/payments/payments?invoiceId={invoice}")).EnumerateArray()];

    public async Task AssertOwedAsync(Guid invoice, string paid, string outstanding)
    {
        var receivable = await ReadAsync($"/api/payments/receivables/{invoice}");
        Assert.Equal((paid, outstanding), (Text(receivable, "paid"), Text(receivable, "outstanding")));
    }

    /// <summary>The document is a draft without a number, and nothing was paid, moved, numbered or sent for it.</summary>
    public async Task AssertUntouchedAsync(Guid invoice)
    {
        var read = await InvoiceAsync(invoice);
        Assert.Equal(("draft", null), (Text(read, "status"), Text(read, "number")));
        Assert.Equal(0, await CountAsync("payments.payments", $"invoice_id = '{invoice}'"));
        Assert.Equal(100m, await Sales.StockAsync(Shop, Product));
    }

    public async Task<long> CountAsync(string table, string where = "true")
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(Sales.Handler.OwnerConnectionString, Ct);
        return await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM {table} WHERE tenant_id = '{Sales.Tenant.Value}' AND {where}", Ct);
    }

    /// <summary>Refused because the amount is not what is left; the answer says how much is, outside of its message.</summary>
    public static async Task AssertLeftAsync(Task<HttpResponseMessage> call, string? toPay)
    {
        var response = await call;
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(
            (HttpStatusCode.Conflict, "sales.retail_payment_must_equal_total", toPay),
            (response.StatusCode, Text(problem, "code"), Text(problem, "toPay")));

        // The message names the typed amount alone; whoever is not told what is left finds it nowhere (the drafts are 100.00).
        var named = Assert.Single(Regex.Matches(Text(problem, "title")!, @"\d+\.\d\d")).Value;
        Assert.NotEqual(toPay ?? "100.00", named);
    }

    public static async Task<JsonElement> OkAsync(Task<HttpResponseMessage> call)
    {
        var response = await call;
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    public static Guid Id(JsonElement element) => element.GetProperty("id").GetGuid();

    public static string? Text(JsonElement element, string name) => element.TryGetProperty(name, out var value) ? value.GetString() : null;
}
