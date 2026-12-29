using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Authorization;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Reporting.Contracts;
using Microsoft.Extensions.DependencyInjection;
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// Today by shop on the home page: what each shop sold, and the money the day total of its till counts. An Azerbaijani company that
/// pays no VAT sells at 25.00 a piece.
/// </summary>
public sealed class HomeShopsDayTests(PostgresFixture postgres, RefundHost host)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<RefundHost>
{
    private SalesHarness _sales = null!;

    private Guid _shop;

    private Guid _second;

    private Guid _customer;

    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private DateOnly Today => DateOnly.Parse(_sales.Today, CultureInfo.InvariantCulture);

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _sales = SalesHarness.OnHost(host.Harness, "home-day", "AZ", "AZN");
        await _sales.InitializeAsync();
        _shop = await _sales.CreateWarehouseAsync();
        _second = await _sales.CreateWarehouseAsync("SECOND");
        _customer = await _sales.CreateCustomerAsync();
        _product = await _sales.CreateProductAsync(vatRate: "18");
        await _sales.TrackedAsync(async () =>
        {
            await _sales.ReceiveAsync(_shop, _product, 100m, 10m);
            await _sales.ReceiveAsync(_second, _product, 100m, 10m);
        });
        await _sales.StopVatAsync("2026-01-01");
        await DayOfTradeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task Each_shop_shows_what_it_sold_today_and_the_money_its_day_total_counts()
    {
        var home = await HomeAsync(_sales.Client);

        var day = home.GetProperty("day");
        Assert.Equal(
            [(_shop, "Warehouse MAIN", "75.00", "45.00"), (_second, "Warehouse SECOND", "50.00", "51.00")],
            day.GetProperty("shops").EnumerateArray().Select(shop => (
                shop.GetProperty("warehouseId").GetGuid(), Text(shop, "name")!, Text(shop, "sales")!, Text(shop, "money")!)));
        Assert.Equal(("125.00", "96.00"), (Text(day, "sales"), Text(day, "money")));

        // The same money as the till's day total, shop by shop and together.
        Assert.Equal(45.00m, await CountedAsync($"&warehouseId={_shop}"));
        Assert.Equal(51.00m, await CountedAsync($"&warehouseId={_second}"));
        Assert.Equal(96.00m, await CountedAsync(string.Empty));

        // A past date has its figures, and no "today".
        Assert.Equal(JsonValueKind.Null, (await HomeAsync(_sales.Client, $"?asOf={_sales.TodayPlus(-1)}")).GetProperty("day").ValueKind);
    }

    /// <summary>The start page asks for today alone; it is the dashboard's, for whoever may read both the sales and the money.</summary>
    [Fact]
    public async Task Today_on_its_own_is_the_day_of_the_dashboard()
    {
        const string Path = "/api/reporting/dashboard/day";
        var alone = await ReadAsync(_sales.Client, Path);

        var home = await HomeAsync(_sales.Client);
        Assert.Equal((_sales.Today, "AZN"), (Text(alone, "today"), Text(alone, "currency")));
        Assert.Equal("125.00", Text(alone.GetProperty("day"), "sales"));
        Assert.Equal(home.GetProperty("day").GetRawText(), alone.GetProperty("day").GetRawText());

        foreach (var right in (string[])[PaymentsPermissions.Read, ReportingPermissions.SalesReport])
        {
            var member = await MemberWithoutAsync(right);
            Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync(Path, Ct)).StatusCode);
        }
    }

    [Fact]
    public async Task The_largest_customers_are_those_of_the_sales_report()
    {
        var other = await _sales.CreateCustomerAsync("Baku MMC", "5261040828");
        await PostedAsync(other, _shop, 8m, _sales.Today);

        var top = (await HomeAsync(_sales.Client)).GetProperty("sales").GetProperty("top");

        var report = await ReadAsync(_sales.Client, $"/api/reporting/sales?from={_sales.Today[..8]}01&to={_sales.Today}&groupBy=customer");
        Assert.Equal(
            report.GetProperty("rows").EnumerateArray().Select(row => (Guid.Parse(Text(row, "key")!), Text(row, "net"))).Order(),
            top.GetProperty("rows").EnumerateArray().Select(row => (row.GetProperty("customerId").GetGuid(), Text(row, "net"))).Order());
        Assert.Equal(other, top.GetProperty("rows")[0].GetProperty("customerId").GetGuid());
        Assert.Equal("Baku MMC", Text(top.GetProperty("rows")[0], "name"));
        Assert.Equal(Text(report.GetProperty("totals"), "net"), Text(top, "total"));
        Assert.Equal((0, "0.00"), (top.GetProperty("others").GetInt32(), Text(top, "othersNet")));
    }

    [Fact]
    public async Task Readers_at_the_same_moment_see_only_what_their_own_rights_and_company_show()
    {
        var withoutMoney = await MemberWithoutAsync(PaymentsPermissions.Read);
        var withoutSales = await MemberWithoutAsync(ReportingPermissions.SalesReport);
        await using var stranger = SalesHarness.OnHost(host.Harness, "home-day-other", "AZ", "AZN");
        await stranger.InitializeAsync();

        // Three times over, so that they meet: the answers are shared by whoever asks for the same.
        HttpClient[] readers = [_sales.Client, withoutMoney, withoutSales, stranger.Client];
        var homes = await Task.WhenAll(Enumerable.Range(0, 12).Select(number => HomeAsync(readers[number % 4])));

        for (var number = 0; number < homes.Length; number++)
        {
            var home = homes[number];
            var day = home.GetProperty("day");
            var shops = day.GetProperty("shops").EnumerateArray().ToList();
            var (sales, money) = (number % 4) switch
            {
                0 => ("125.00", "96.00"),
                1 => ("125.00", null),
                2 => (null, "96.00"),
                _ => ("0.00", "0.00"),
            };
            Assert.Equal((sales, money), (Text(day, "sales"), Text(day, "money")));
            Assert.Equal(number % 4 == 3 ? 0 : 2, shops.Count);
            Assert.All(shops, shop => Assert.Equal((sales is null, money is null), (Text(shop, "sales") is null, Text(shop, "money") is null)));
            Assert.Equal(sales is null, home.GetProperty("sales").ValueKind == JsonValueKind.Null);
        }
    }

    /// <summary>
    /// Main: 100.00 sold and 25.00 of it returned; 60.00 taken, 10.00 given back, 15.00 given back and undone, 5.00 of an order given back.
    /// Second: 50.00 sold; 40.00 taken for main's invoice, 31.00 for an order, and yesterday's 20.00 undone.
    /// </summary>
    private async Task DayOfTradeAsync()
    {
        var yesterday = await PostedAsync(_customer, _second, 1m, _sales.TodayPlus(-1));
        var invoice = await PostedAsync(_customer, _shop, 4m, _sales.Today);
        await PostedAsync(_customer, _second, 2m, _sales.Today);
        await PaidAsync(invoice, "60.00", "cash", _sales.Today, _shop);
        await PaidAsync(invoice, "40.00", "card", _sales.Today, _second);
        var wrong = await PaidAsync(yesterday, "20.00", "cash", _sales.TodayPlus(-1), _second);
        await CreatedAsync(UndoAsync(_sales.Client, wrong, Today));

        var note = await CreatedAsync(_sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice.Id}/credit-notes",
            new { issueDate = _sales.Today, lines = new[] { new { invoiceLineId = invoice.Line, quantity = "1" } } }));
        await _sales.PostAndReadAsync(note.GetProperty("id").GetGuid());
        await CreatedAsync(RefundAsync(_sales.Client, invoice, "10.00", "cash", till: _shop));
        var refund = await CreatedAsync(RefundAsync(_sales.Client, invoice, "15.00", "card", Today, _shop));
        await CreatedAsync(UndoRefundAsync(_sales.Client, refund.GetProperty("id").GetGuid(), Today));

        var order = await _sales.AdvanceOrderAsync(_customer, _shop, _product, "4", "25.00");
        await _sales.TakenAsync(order, "31.00", "cash", _second);
        await _sales.GivenBackAsync(order, "5.00", "cash");
    }

    private async Task<PostedInvoice> PostedAsync(Guid customer, Guid shop, decimal pieces, string date)
    {
        var draft = await _sales.DraftAsync(customer, shop, _product, pieces, 25m, date);
        return new PostedInvoice(draft, (await _sales.PostAndReadAsync(draft)).GetProperty("lines")[0].GetProperty("id").GetGuid());
    }

    private async Task<Guid> PaidAsync(PostedInvoice invoice, string amount, string method, string date, Guid till) =>
        (await CreatedAsync(_sales.PostJsonAsync(
            "/api/payments/payments",
            new { invoiceId = invoice.Id, amount, method, paymentDate = date, warehouseId = till }))).GetProperty("id").GetGuid();

    private async Task<HttpClient> MemberWithoutAsync(string right)
    {
        var member = await MemberAsync(host.Harness, _sales.Client, "Sales");
        var every = host.Harness.Factory.Services.GetRequiredService<PermissionSet>().All;
        await GrantAsync(host.Harness, _sales.Client, member.Email, [.. every.Where(permission => permission != right)]);
        return member.Browser;
    }

    /// <summary>What the day total says the day brought, over every way of paying.</summary>
    private async Task<decimal> CountedAsync(string shop)
    {
        var day = await ReadAsync(_sales.Client, $"/api/payments/day-totals?date={_sales.Today}{shop}");
        return Result("cash") + Result("card") + Result("bank");

        decimal Result(string method) => decimal.Parse(Text(day.GetProperty(method), "result")!, CultureInfo.InvariantCulture);
    }

    private static Task<JsonElement> HomeAsync(HttpClient browser, string query = "") => ReadAsync(browser, $"/api/reporting/dashboard{query}");

    private static async Task<JsonElement> ReadAsync(HttpClient browser, string path)
    {
        var response = await browser.GetAsync(path, Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static string? Text(JsonElement row, string name) => row.GetProperty(name).GetString();
}
