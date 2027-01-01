using System.Globalization;
using System.Net;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Payments;
using ErpCore.IntegrationTests.Sales;

namespace ErpCore.IntegrationTests.Reporting;

/// <summary>The month end's checks of stock, receivables, sales and VAT, and its counts of drafts (ERPCO-952), in a company that pays VAT.</summary>
public sealed class MonthEndTests(PostgresFixture postgres, RefundHost host)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<RefundHost>
{
    private const string Route = "/api/reporting/month-end";

    private SalesHarness _sales = null!;

    private Guid _shop;

    private Guid _product;

    private Guid _customer;

    private static DateOnly First => new(RefundHost.Today.Year, RefundHost.Today.Month, 1);

    private static DateOnly Before => First.AddDays(-1);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _sales = SalesHarness.OnHost(host.Harness, "month-end");
        await _sales.InitializeAsync();
        _shop = await _sales.CreateWarehouseAsync("SHOP");
        _product = await _sales.CreateProductAsync();
        _customer = await _sales.CreateCustomerAsync();
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(_shop, _product, 10m, 1.00m, Text(Before)));
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task Each_figure_stands_in_its_month_and_matches_the_journal()
    {
        var (earlier, line) = await SoldAsync(2m, Before);
        await SoldAsync(3m, RefundHost.Today);
        var note = (await RefundCompany.CreatedAsync(_sales.PostJsonAsync(
            $"/api/sales/invoices/{earlier}/credit-notes",
            new { issueDate = _sales.Today, lines = new[] { new { invoiceLineId = line, quantity = "1" } } }))).GetProperty("id").GetGuid();
        await _sales.TrackedAsync(() => _sales.PostAndReadAsync(note));

        var month = await ReadAsync(_sales.Client);
        Assert.Equal(
            (Month(First), Text(First), Text(First.AddMonths(1).AddDays(-1)), "PLN"),
            (Field(month, "month"), Field(month, "from"), Field(month, "to"), Field(month, "currency")));
        Assert.Equal(
            [
                (1, "stockValue", "6.00", "6.00", "0.00", true),
                (2, "receivables", "98.40", "98.40", "0.00", true),
                (3, "salesNet", "40.00", "40.00", "0.00", true),
                (4, "salesVat", "9.20", "9.20", "0.00", true),
            ],
            Checks(month));

        Assert.Equal(
            [
                (1, "stockValue", "8.00", "8.00", "0.00", true),
                (2, "receivables", "49.20", "49.20", "0.00", true),
                (3, "salesNet", "40.00", "40.00", "0.00", true),
                (4, "salesVat", "9.20", "9.20", "0.00", true),
            ],
            Checks(await ReadAsync(_sales.Client, $"?month={Month(Before)}")));
    }

    [Fact]
    public async Task An_invoice_the_ledger_refused_is_the_difference()
    {
        await _sales.UnmapAsync("vat_output");
        await SoldAsync(1m, RefundHost.Today);

        var checks = Checks(await ReadAsync(_sales.Client));

        Assert.Equal((2, "receivables", "24.60", "0.00", "24.60", false), checks[1]);
        Assert.Equal((3, "salesNet", "20.00", "0.00", "20.00", false), checks[2]);
        Assert.Equal((4, "salesVat", "4.60", "0.00", "4.60", false), checks[3]);
    }

    [Theory]
    [InlineData(new[] { "ledger.read" }, new int[0])]
    [InlineData(new[] { "ledger.read", "reporting.stock" }, new int[0])]
    [InlineData(new[] { "ledger.read", "reporting.stock", "inventory.cost.read" }, new[] { 1 })]
    [InlineData(new[] { "ledger.read", "reporting.receivables" }, new[] { 2 })]
    [InlineData(new[] { "ledger.read", "reporting.sales" }, new[] { 3, 4 })]
    public async Task A_figure_shows_only_to_who_may_open_its_report(string[] permissions, int[] shown)
    {
        var member = await LocationScopeSetup.MemberAsync(host.Harness, _sales.Client, "Sales");
        await LocationScopeSetup.GrantAsync(host.Harness, _sales.Client, member.Email, permissions);

        var checks = Checks(await ReadAsync(member.Browser));

        Assert.Equal([1, 2, 3, 4], checks.Select(check => check.Number));
        Assert.Equal(shown, checks.Where(check => check.Documents is not null).Select(check => check.Number));
        Assert.All(
            checks.Where(check => !shown.Contains(check.Number)),
            check => Assert.Equal((null, null, null, null), (check.Documents, check.Journal, check.Difference, check.Matches)));
    }

    [Fact]
    public async Task A_text_that_is_no_month_is_refused_and_says_how_one_is_written()
    {
        var response = await _sales.Client.GetAsync($"{Route}?month=2026-13", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains("reporting.request_invalid", problem, StringComparison.Ordinal);
        Assert.Contains("2026-12", problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_drafts_of_sales_are_counted_up_to_a_day_without_the_marked_ones()
    {
        await SoldAsync(1m, Before);
        await _sales.DraftAsync(_customer, _shop, _product, 1m, 20.00m, Text(Before));
        await _sales.DraftAsync(_customer, _shop, _product, 1m, 20.00m, Text(First));
        var marked = await _sales.DraftAsync(_customer, _shop, _product, 1m, 20.00m, Text(Before));
        Assert.Equal(
            HttpStatusCode.OK, (await _sales.PostJsonAsync($"/api/sales/invoices/{marked}/mark-for-deletion", new { })).StatusCode);

        Assert.Equal(1, await CountAsync($"/api/sales/invoices/drafts/count?to={Text(Before)}"));
        Assert.Equal(2, await CountAsync("/api/sales/invoices/drafts/count"));
    }

    [Fact]
    public async Task The_drafts_of_stock_are_counted_without_the_marked_ones()
    {
        const string Drafts = "/api/inventory/documents/drafts";
        var body = new { kind = "receipt", warehouseId = _shop, lines = new[] { new { productId = _product, quantity = "1", unitCost = "1" } } };
        await RefundCompany.CreatedAsync(_sales.PostJsonAsync(Drafts, body));
        var marked = (await RefundCompany.CreatedAsync(_sales.PostJsonAsync(Drafts, body))).GetProperty("id").GetGuid();
        Assert.Equal(2, await CountAsync($"{Drafts}/count"));

        Assert.Equal(HttpStatusCode.OK, (await _sales.PostJsonAsync($"{Drafts}/{marked}/mark-for-deletion", new { })).StatusCode);

        Assert.Equal(1, await CountAsync($"{Drafts}/count"));
    }

    private async Task<(Guid Invoice, Guid Line)> SoldAsync(decimal quantity, DateOnly date)
    {
        var invoice = await _sales.DraftAsync(_customer, _shop, _product, quantity, 20.00m, Text(date));
        JsonElement posted = default;
        await _sales.TrackedAsync(async () => posted = await _sales.PostAndReadAsync(invoice));
        return (invoice, posted.GetProperty("lines")[0].GetProperty("id").GetGuid());
    }

    private async Task<int> CountAsync(string path) => (await GetAsync(_sales.Client, path)).GetProperty("count").GetInt32();

    private static Task<JsonElement> ReadAsync(HttpClient browser, string query = "") => GetAsync(browser, Route + query);

    private static async Task<JsonElement> GetAsync(HttpClient browser, string path)
    {
        var response = await browser.GetAsync(path, Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path} answered {(int)response.StatusCode}: {body}");
        return JsonDocument.Parse(body).RootElement;
    }

    private static string Text(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Month(DateOnly date) => date.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    private static string? Field(JsonElement element, string name) => element.GetProperty(name).GetString();

    private static List<(int Number, string Key, string? Documents, string? Journal, string? Difference, bool? Matches)> Checks(JsonElement view) =>
    [
        .. view.GetProperty("checks").EnumerateArray().Select(check => (
            check.GetProperty("number").GetInt32(),
            Field(check, "key")!,
            Field(check, "documents"),
            Field(check, "journal"),
            Field(check, "difference"),
            check.GetProperty("matches") is { ValueKind: not JsonValueKind.Null } matches ? matches.GetBoolean() : (bool?)null)),
    ];
}
