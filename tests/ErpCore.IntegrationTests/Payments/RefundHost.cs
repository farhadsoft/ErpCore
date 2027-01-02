using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Infrastructure;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// One host per refund test class, with two things the tests move: a clock that stands at 20:30 UTC, when Baku already has the next day
/// and Warsaw does not, and the invoice read, which a Fact may change to show what the database cannot be brought to say. Every Fact
/// opens a company of its own.
/// </summary>
public sealed class RefundHost : IAsyncDisposable
{
    private BffHarness? _harness;

    internal BffHarness Harness => _harness ?? throw new InvalidOperationException("The host has not been started.");

    internal InvoiceReads Reads { get; } = new();

    /// <summary>What a Fact with a host of its own adds to the services, set before the start.</summary>
    internal Action<IServiceCollection>? Added { get; init; }

    internal DebtSaves Saves { get; } = new();

    /// <summary>The day in UTC and in Warsaw. It is tomorrow by the real clock, because the browser drops cookies by the real clock.</summary>
    internal static DateOnly Today { get; } = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1);

    internal async ValueTask EnsureStartedAsync(PostgresFixture postgres)
    {
        if (_harness is not null)
        {
            return;
        }

        var harness = new BffHarness(
            postgres,
            configureServices: services =>
            {
                Reads.Decorate(services);
                Added?.Invoke(services);
                Saves.Decorate(services);
            },
            now: new DateTimeOffset(Today.ToDateTime(new TimeOnly(20, 30)), TimeSpan.Zero));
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
}

/// <summary>What the host reads about one invoice, changed by a Fact: the function gets the real answer and the number of the call in its request.</summary>
internal sealed class InvoiceReads
{
    public Func<InvoiceBalanceInfo, int, InvoiceBalanceInfo>? Change { get; set; }

    public void Decorate(IServiceCollection services)
    {
        var real = services.Single(service => service.ServiceType == typeof(ISalesInvoiceQuery)).ImplementationType!;
        services.AddScoped<ISalesInvoiceQuery>(provider =>
            new Decorated((ISalesInvoiceQuery)ActivatorUtilities.CreateInstance(provider, real), this));
    }

    private sealed class Decorated(ISalesInvoiceQuery real, InvoiceReads reads) : ISalesInvoiceQuery
    {
        private int _calls;

        public async Task<InvoiceBalanceInfo?> GetAsync(Guid invoiceId, CancellationToken cancellationToken)
        {
            var invoice = await real.GetAsync(invoiceId, cancellationToken);
            _calls++;
            return invoice is not null && reads.Change is { } change ? change(invoice, _calls) : invoice;
        }

        public Task<IReadOnlyList<InvoiceBalanceInfo>> GetManyAsync(IReadOnlyCollection<Guid> invoiceIds, CancellationToken cancellationToken) =>
            real.GetManyAsync(invoiceIds, cancellationToken);

        public Task<IReadOnlyList<CustomerInvoiceInfo>> OfCustomerAsync(Guid customerId, CancellationToken cancellationToken) =>
            real.OfCustomerAsync(customerId, cancellationToken);

        public Task<IReadOnlyList<PostedDocumentInfo>> PostedAsync(DateOnly? from, DateOnly? until, CancellationToken cancellationToken) =>
            real.PostedAsync(from, until, cancellationToken);

        public Task<IReadOnlyList<PostedLineInfo>> PostedLinesAsync(
            DateOnly? from, DateOnly? until, IReadOnlyCollection<Guid>? warehouseIds, CancellationToken cancellationToken) =>
            real.PostedLinesAsync(from, until, warehouseIds, cancellationToken);

        public Task<IReadOnlyList<PostedTotalInfo>> PostedTotalsAsync(PostedTotalsQuery query, CancellationToken cancellationToken) =>
            real.PostedTotalsAsync(query, cancellationToken);

        public Task<IReadOnlyList<PostedNetInfo>> PostedNetsAsync(DateOnly from, DateOnly until, CancellationToken cancellationToken) =>
            real.PostedNetsAsync(from, until, cancellationToken);

        public Task<IReadOnlyList<MonthlyNet>> NetByMonthAsync(DateOnly from, DateOnly until, CancellationToken cancellationToken) =>
            real.NetByMonthAsync(from, until, cancellationToken);

        public IAsyncEnumerable<InvoiceDebtInfo> DebtsAsync(DateOnly until, CancellationToken cancellationToken) =>
            real.DebtsAsync(until, cancellationToken);

        public Task<IReadOnlySet<Guid>> InWarehousesAsync(
            IReadOnlyCollection<Guid> invoiceIds,
            IReadOnlyCollection<Guid> warehouseIds,
            CancellationToken cancellationToken) =>
            real.InWarehousesAsync(invoiceIds, warehouseIds, cancellationToken);
    }
}

/// <summary>The saving of customers' old debts from a file, which a Fact may make refuse; every other call is the real one.</summary>
internal sealed class DebtSaves
{
    public Error? Refusal { get; set; }

    public void Decorate(IServiceCollection services) =>
        services.AddScoped<IOpeningDebtService>(provider =>
            new Decorated(ActivatorUtilities.CreateInstance<OpeningDebtService>(provider), this));

    private sealed class Decorated(IOpeningDebtService real, DebtSaves saves) : IOpeningDebtService
    {
        public Task<Result<T>> RecordFileAsync<T>(
            IReadOnlyList<OpeningDebtLine> lines, Func<OpeningDebtsSaved, T> answer, CancellationToken cancellationToken)
            where T : class =>
            saves.Refusal is { } refusal
                ? Task.FromResult(Result.Failure<T>(refusal))
                : real.RecordFileAsync(lines, answer, cancellationToken);

        public Task<Result<IReadOnlyList<OpeningDebtView>>> ListAsync(Guid? customerId, CancellationToken cancellationToken) =>
            real.ListAsync(customerId, cancellationToken);

        public Task<Result<OpeningDebtsSaved>> RecordAsync(IReadOnlyList<OpeningDebtLine> lines, CancellationToken cancellationToken) =>
            real.RecordAsync(lines, cancellationToken);

        public Task<Result<OpeningDebtTerms>> TermsAsync(CancellationToken cancellationToken) => real.TermsAsync(cancellationToken);

        public Task<IReadOnlyList<StandingOldDebt>> StandingAsync(
            IReadOnlyCollection<Guid> customers, CancellationToken cancellationToken) =>
            real.StandingAsync(customers, cancellationToken);

        public Task<Result<OpeningDebtView>> ReverseAsync(Guid id, string? reason, CancellationToken cancellationToken) =>
            real.ReverseAsync(id, reason, cancellationToken);
    }
}

/// <summary>
/// A Polish company that sells 4 pieces at 25.00 with no VAT, so an invoice is 100.00 and one piece returned is 25.00. Its shop is
/// warehouse MAIN. The calls answer the raw response where a test asserts a refusal, and fail the test themselves where it does not.
/// </summary>
internal sealed class RefundCompany : IAsyncDisposable
{
    private RefundCompany(SalesHarness sales) => Sales = sales;

    public SalesHarness Sales { get; }

    public Guid Shop { get; private set; }

    public Guid Customer { get; private set; }

    public Guid Product { get; private set; }

    public static DateOnly Today => RefundHost.Today;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<RefundCompany> OpenAsync(RefundHost host, string prefix)
    {
        var company = new RefundCompany(SalesHarness.OnHost(host.Harness, prefix));
        await company.Sales.InitializeAsync();
        company.Shop = await company.Sales.CreateWarehouseAsync();
        company.Customer = await company.Sales.CreateCustomerAsync();
        company.Product = await company.Sales.CreateProductAsync(vatRate: "np");
        // These tests are about money and set the company's start date, which no goods receipt may precede: the goods arrive today,
        // and the sales dated earlier are let below none (GH #889).
        var allowed = await company.Sales.PutJsonAsync("/api/inventory/settings", new { allowNegativeStock = true });
        Assert.True(allowed.StatusCode == HttpStatusCode.OK, await allowed.Content.ReadAsStringAsync(Ct));
        await company.Sales.TrackedAsync(
            () => company.Sales.ReceiveAsync(company.Shop, company.Product, 100m, 10.00m, company.Sales.Today));
        return company;
    }

    public ValueTask DisposeAsync() => Sales.DisposeAsync();

    /// <summary>A posted invoice of 100.00, sold ten days ago from <paramref name="shop"/> (the company's shop unless named).</summary>
    public async Task<PostedInvoice> InvoiceAsync(Guid? shop = null)
    {
        var draft = await Sales.DraftAsync(Customer, shop ?? Shop, Product, 4m, 25.00m, Text(Today.AddDays(-10)));
        var posted = await Sales.PostAndReadAsync(draft);
        Assert.Equal("100.00", posted.GetProperty("gross").GetString());
        return new PostedInvoice(draft, posted.GetProperty("lines")[0].GetProperty("id").GetGuid());
    }

    /// <summary>
    /// A posted invoice of 100.00 for a service, with an empty shop id. The API never makes one; the column allows it and the read has a
    /// rule for it, so the draft is written as the owner.
    /// </summary>
    public async Task<PostedInvoice> InvoiceWithoutShopAsync()
    {
        var service = await Sales.CreateProductAsync("S-1", kind: "service", vatRate: "np");
        var draft = await Sales.DraftAsync(Customer, Shop, service, 4m, 25.00m, Text(Today.AddDays(-10)));
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(Sales.Handler.OwnerConnectionString, Ct))
        {
            Assert.Equal(1, await TestDatabase.ExecuteAsync(owner, $"UPDATE sales.invoices SET warehouse_id = '{Guid.Empty}' WHERE id = '{draft}'", Ct));
        }

        var posted = await Sales.PostAndReadAsync(draft);
        Assert.Equal(Guid.Empty, posted.GetProperty("warehouseId").GetGuid());
        return new PostedInvoice(draft, posted.GetProperty("lines")[0].GetProperty("id").GetGuid());
    }

    /// <summary>
    /// An invoice of 100.00, paid (by bank unless named) and returned in full, both five days ago: the company owes the buyer 100.00.
    /// </summary>
    public async Task<PostedInvoice> OwedInvoiceAsync(Guid? shop = null, string paidBy = "bank")
    {
        var invoice = await InvoiceAsync(shop);
        await CreatedAsync(PayAsync(invoice, "100.00", paidBy, Today.AddDays(-5)));
        await CreditAsync(invoice, 4, Today.AddDays(-5));
        return invoice;
    }

    /// <summary>A posted return of <paramref name="pieces"/> pieces at 25.00.</summary>
    public async Task CreditAsync(PostedInvoice invoice, int pieces, DateOnly date) =>
        await PostNoteAsync(invoice, new
        {
            issueDate = Text(date),
            lines = new[] { new { invoiceLineId = invoice.Line, quantity = pieces.ToString(CultureInfo.InvariantCulture) } },
        });

    public Task<HttpResponseMessage> PayAsync(PostedInvoice invoice, string amount, string method, DateOnly date, Guid? till = null) =>
        Sales.PostJsonAsync(
            "/api/payments/payments",
            new { invoiceId = invoice.Id, amount, method, paymentDate = Text(date), warehouseId = till });

    /// <summary>A refund with a key of its own unless one is given.</summary>
    public Task<HttpResponseMessage> RefundAsync(
        PostedInvoice invoice,
        string amount,
        string method,
        DateOnly? date = null,
        Guid? till = null,
        string? key = null) =>
        RefundAsync(Sales.Client, invoice, amount, method, date, till, key);

    public static Task<HttpResponseMessage> RefundAsync(
        HttpClient browser,
        PostedInvoice invoice,
        string amount,
        string method,
        DateOnly? date = null,
        Guid? till = null,
        string? key = null) =>
        BffHarness.PostJsonAsync(
            browser,
            "/api/payments/refunds",
            new { invoiceId = invoice.Id, amount, method, refundDate = date is { } day ? Text(day) : null, warehouseId = till },
            new Dictionary<string, string> { ["Idempotency-Key"] = key ?? Guid.NewGuid().ToString("N") });

    /// <summary>Takes a payment back; without a key unless one is given, as the route allows.</summary>
    public Task<HttpResponseMessage> UndoAsync(Guid payment, DateOnly date, string? reason = "Typed twice", string? key = null) =>
        UndoAsync(Sales.Client, payment, date, reason, key);

    public static Task<HttpResponseMessage> UndoAsync(
        HttpClient browser,
        Guid payment,
        DateOnly date,
        string? reason = "Typed twice",
        string? key = null) =>
        BffHarness.PostJsonAsync(
            browser,
            $"/api/payments/payments/{payment}/reverse",
            new { date = Text(date), reason },
            key is null ? null : new Dictionary<string, string> { ["Idempotency-Key"] = key });

    /// <summary>Takes a refund back, with a key of its own unless one is given.</summary>
    public Task<HttpResponseMessage> UndoRefundAsync(Guid refund, DateOnly date, string? reason = "Typed twice", string? key = null) =>
        UndoRefundAsync(Sales.Client, refund, date, reason, key);

    public static Task<HttpResponseMessage> UndoRefundAsync(
        HttpClient browser,
        Guid refund,
        DateOnly date,
        string? reason = "Typed twice",
        string? key = null) =>
        BffHarness.PostJsonAsync(
            browser,
            $"/api/payments/refunds/{refund}/reverse",
            new { date = Text(date), reason },
            new Dictionary<string, string> { ["Idempotency-Key"] = key ?? Guid.NewGuid().ToString("N") });

    /// <summary>The id of a payment recorded on the invoice.</summary>
    public async Task<Guid> PaidAsync(PostedInvoice invoice, string amount, DateOnly date, string method = "bank", Guid? till = null) =>
        (await CreatedAsync(PayAsync(invoice, amount, method, date, till))).GetProperty("id").GetGuid();

    /// <summary>The lines of the exported CSV, its header first.</summary>
    public async Task<string[]> FileAsync(string query)
    {
        var response = await Sales.Client.GetAsync($"/api/payments/payments/export?{query}&format=csv", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var bytes = await response.Content.ReadAsByteArrayAsync(Ct);
        return Encoding.UTF8.GetString(bytes[3..]).Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>
    /// An invited member with the role, signed in from a browser of their own, and their user id. The invitation is accepted in the
    /// admin's browser: a fresh one has no company yet.
    /// </summary>
    public async Task<(HttpClient Browser, Guid User)> MemberAsync(string prefix, string role)
    {
        var email = $"{prefix}-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(Sales.Client, email, [role])).StatusCode);
        await Sales.Handler.AcceptInvitationAsync(email);
        var browser = Sales.Handler.NewBrowser();
        await BffHarness.LoginAsync(browser, email);
        var user = await browser.GetFromJsonAsync<JsonElement>("/bff/user", Ct);
        Assert.Equal(email, user.GetProperty("email").GetString());
        return (browser, Guid.Parse(user.GetProperty("userId").GetString()!));
    }

    public Task<JsonElement> ReceivableAsync(PostedInvoice invoice) => ReadAsync($"/api/payments/receivables/{invoice.Id}");

    /// <summary>The payment list, optionally filtered: payments and refunds.</summary>
    public async Task<List<JsonElement>> RowsAsync(string query = "") =>
        [.. (await ReadAsync($"/api/payments/payments{query}")).EnumerateArray()];

    /// <summary>The refunds of the invoice and their undos.</summary>
    public async Task<int> RefundCountAsync(PostedInvoice invoice) =>
        (await RowsAsync($"?invoiceId={invoice.Id}")).Count(row => row.GetProperty("kind").GetString() is "refund" or "refund_undo");

    public async Task<JsonElement> ReadAsync(string path)
    {
        var response = await Sales.Client.GetAsync(path, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    public async Task SetTimeZoneAsync(string timeZone) =>
        Assert.True((await Sales.PutJsonAsync("/api/identity/company/time-zone", new { timeZone })).IsSuccessStatusCode);

    public async Task DeactivateAsync(Guid warehouse, string code)
    {
        var response = await Sales.PutJsonAsync($"/api/inventory/warehouses/{warehouse}", new { code, name = $"Warehouse {code}", isActive = false });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    public static async Task<JsonElement> CreatedAsync(Task<HttpResponseMessage> call)
    {
        var response = await call;
        Assert.True(
            response.StatusCode == HttpStatusCode.Created,
            $"answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    public static async Task RefusedAsync(Task<HttpResponseMessage> call, HttpStatusCode status, string code)
    {
        var response = await call;
        Assert.True(
            response.StatusCode == status,
            $"answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        Assert.Equal(code, await SalesHarness.CodeOf(response));
    }

    public static string Text(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private async Task PostNoteAsync(PostedInvoice invoice, object body)
    {
        var note = (await CreatedAsync(Sales.PostJsonAsync($"/api/sales/invoices/{invoice.Id}/credit-notes", body))).GetProperty("id").GetGuid();
        await Sales.PostAndReadAsync(note);
    }
}

/// <summary>A posted invoice and its one line.</summary>
internal sealed record PostedInvoice(Guid Id, Guid Line);
