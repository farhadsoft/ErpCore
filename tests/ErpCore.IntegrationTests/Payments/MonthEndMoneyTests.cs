using System.Globalization;
using System.Net;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// The money checks of a month end (ERPCO-952) in an Azerbaijani company that pays no VAT, so it takes money on orders and pays
/// suppliers. Every kind of money has an amount of its own: one left out of the documents would leave a difference.
/// </summary>
public sealed class MonthEndMoneyTests(PostgresFixture postgres, RefundHost host)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<RefundHost>
{
    private const string Route = "/api/payments/month-end";

    private SalesHarness _sales = null!;

    private Guid _shop;

    /// <summary>The first day of the company's month: its own day, since the host's clock may stand in another one.</summary>
    private DateOnly First => DateOnly.ParseExact($"{_sales.Today[..7]}-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private DateOnly Before => First.AddDays(-1);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _sales = SalesHarness.OnHost(host.Harness, "month-end-money", "AZ", "AZN");
        await _sales.InitializeAsync();
        _shop = await _sales.CreateWarehouseAsync("SHOP");
        await _sales.StopVatAsync("2026-01-01");
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task Every_kind_of_money_stands_in_its_month_and_matches_the_journal()
    {
        var product = await _sales.CreateProductAsync(vatRate: "18");
        var customer = await _sales.CreateCustomerAsync();
        var supplier = await _sales.SupplierAsync();
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(_shop, product, 20m, 6m, Text(Before)));
        await _sales.BoughtAsync(_shop, product, supplier, "80.00", Text(Before));

        // The last day of the month before: opening money and an expense.
        await _sales.StartedAsync(Before);
        await _sales.OpenedAsync("500.00", shop: _shop, date: Before);
        await _sales.OpenedAsync("1000.00", "bank", date: Before);
        var expense = await _sales.SpentAsync(Text(Before), "3.00", shop: _shop);

        // Money on orders: 100.00 in cash, half of it used; 40.00 by bank, 15.00 given back; 7.00 taken back.
        var order = await _sales.AdvanceOrderAsync(customer, _shop, product, "4", "25.00");
        await _sales.TrackedAsync(() => _sales.TakenAsync(order, "100.00", "cash", _shop));
        await _sales.UsedAsync(order, "2");
        var second = await _sales.AdvanceOrderAsync(customer, _shop, product, "4", "25.00");
        await _sales.TrackedAsync(() => _sales.TakenAsync(second, "40.00"));
        await _sales.TrackedAsync(() => _sales.GivenBackAsync(second, "15.00"));
        var typedTwice = Guid.Empty;
        await _sales.TrackedAsync(async () => typedTwice = await _sales.TakenAsync(second, "7.00", "cash", _shop));
        await _sales.TrackedAsync(async () => await CreatedAsync(_sales.UndoAdvanceAsync(typedTwice)));

        // An invoice of 100.00 paid in cash and by card; one piece comes back for 25.00 in cash.
        var invoice = await _sales.DraftAsync(customer, _shop, product, 4m, 25.00m, _sales.Today);
        JsonElement posted = default;
        await _sales.TrackedAsync(async () => posted = await _sales.PostAndReadAsync(invoice));
        var line = posted.GetProperty("lines")[0].GetProperty("id").GetGuid();
        await PaidAsync(invoice, "45.00", "cash");
        await PaidAsync(invoice, "55.00", "card");
        var note = (await CreatedAsync(_sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = _sales.Today, lines = new[] { new { invoiceLineId = line, quantity = "1" } } }))).GetProperty("id").GetGuid();
        await _sales.TrackedAsync(() => _sales.PostAndReadAsync(note));
        await _sales.TrackedAsync(async () =>
            await CreatedAsync(RefundAsync(_sales.Client, new PostedInvoice(invoice, line), "25.00", "cash", till: _shop)));

        // Moves both ways, the owner's money, expenses and suppliers; the expense of the month before is taken back in this one.
        await _sales.MovedAsync(Place.Till(_shop), Place.Bank, "60.00");
        await _sales.MovedAsync(Place.Bank, Place.Till(_shop), "20.00");
        var move = await _sales.MovedAsync(Place.Till(_shop), Place.Bank, "5.00");
        await _sales.MoveUndoneAsync(MoneyMoveCalls.Transfers, move);
        await _sales.OwnerMovedAsync("in", "300.00", "cash", _shop);
        await _sales.OwnerMovedAsync("out", "30.00", "bank");
        await _sales.SpentAsync(_sales.Today, "11.00", shop: _shop);
        await _sales.SpentAsync(_sales.Today, "12.00", method: "bank");
        await _sales.TrackedAsync(async () => await CreatedAsync(_sales.UndoExpenseAsync(expense, _sales.Today)));
        await _sales.PaidSupplierAsync(supplier, "21.00", "80.00", "cash", _shop);
        await _sales.PaidSupplierAsync(supplier, "22.00", "59.00");

        // Cash: 100 + 45 - 25 - 60 + 20 + 300 - 11 + 3 - 21. Bank: 40 - 15 + 55 + 60 - 20 - 30 - 12 - 22. Orders: 50 + 25.
        var month = await ReadAsync(string.Empty);
        Assert.Equal(
            (Text(First)[..7], Text(First), Text(First.AddMonths(1).AddDays(-1)), "AZN"),
            (Field(month, "month"), Field(month, "from"), Field(month, "to"), Field(month, "currency")));
        Assert.Equal(
            [(5, "cash", "351.00", "351.00", "0.00", true), (6, "bank", "56.00", "56.00", "0.00", true), (7, "orderMoney", "75.00", "75.00", "0.00", true)],
            Checks(month));

        Assert.Equal(
            [(5, "cash", "497.00", "497.00", "0.00", true), (6, "bank", "1000.00", "1000.00", "0.00", true), (7, "orderMoney", "0.00", "0.00", "0.00", true)],
            Checks(await ReadAsync($"?month={Text(Before)[..7]}")));

        // A later month has no money of its own, and the orders still hold theirs.
        Assert.Equal(
            [(5, "cash", "0.00", "0.00", "0.00", true), (6, "bank", "0.00", "0.00", "0.00", true), (7, "orderMoney", "75.00", "75.00", "0.00", true)],
            Checks(await ReadAsync($"?month={Text(First.AddMonths(1))[..7]}")));
    }

    [Fact]
    public async Task Money_the_ledger_refused_is_the_difference()
    {
        await _sales.OwnerMovedAsync("in", "300.00", "cash", _shop);
        await _sales.UnmapAsync("owner_money");
        await _sales.OwnerMovedAsync("in", "9.00", "cash", _shop);
        await _sales.OwnerMovedAsync("in", "8.00", "bank");

        Assert.Equal(
            [(5, "cash", "309.00", "300.00", "9.00", false), (6, "bank", "8.00", "0.00", "8.00", false), (7, "orderMoney", "0.00", "0.00", "0.00", true)],
            Checks(await ReadAsync(string.Empty)));
    }

    [Fact]
    public async Task A_till_below_zero_and_the_counts_that_differ_are_named_for_their_month()
    {
        var second = await _sales.CreateWarehouseAsync("SECOND");
        await _sales.OwnerMovedAsync("in", "100.00", "cash", _shop);
        await _sales.OwnerMovedAsync("in", "5.00", "cash", second);
        await _sales.SpentAsync(_sales.Today, "130.00", shop: _shop);
        var count = (await CountedAsync(_shop, "0.00")).GetProperty("id").GetGuid();
        await CountedAsync(second, "5.00");
        await CreatedAsync(KeyedAsync($"/api/payments/till-counts/{count}/reason", new { reason = "Owner's money was not recorded" }));

        var month = await ReadAsync(string.Empty);

        var till = Assert.Single(month.GetProperty("tillsBelowZero").EnumerateArray());
        Assert.Equal(
            (_shop, "Warehouse SHOP", "-30.00"),
            (till.GetProperty("warehouseId").GetGuid(), Field(till, "warehouseName"), Field(till, "balance")));
        Assert.Equal(2, month.GetProperty("counts").GetProperty("total").GetInt32());
        var differing = Assert.Single(month.GetProperty("counts").GetProperty("differing").EnumerateArray());
        Assert.Equal(
            (count, "Warehouse SHOP", _sales.Today, "0.00", "-30.00", "30.00", "Owner's money was not recorded"),
            (differing.GetProperty("id").GetGuid(), Field(differing, "warehouseName"), Field(differing, "date"),
                Field(differing, "counted"), Field(differing, "expected"), Field(differing, "difference"), Field(differing, "reason")));

        // At the end of the month before nothing had moved yet and nobody had counted.
        var before = await ReadAsync($"?month={Text(Before)[..7]}");
        Assert.Empty(before.GetProperty("tillsBelowZero").EnumerateArray());
        Assert.Equal(0, before.GetProperty("counts").GetProperty("total").GetInt32());
    }

    [Theory]
    [InlineData("2026-13")]
    [InlineData("2026-1")]
    [InlineData("2026-01-15")]
    [InlineData("december")]
    public async Task A_text_that_is_no_month_is_refused_and_says_how_one_is_written(string month)
    {
        var response = await _sales.Client.GetAsync($"{Route}?month={month}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains("payments.month_invalid", problem, StringComparison.Ordinal);
        Assert.Contains("2026-12", problem, StringComparison.Ordinal);
    }

    private Task<HttpResponseMessage> KeyedAsync(string path, object body) =>
        BffHarness.PostJsonAsync(_sales.Client, path, body, new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") });

    private Task<JsonElement> CountedAsync(Guid shop, string counted) =>
        CreatedAsync(KeyedAsync("/api/payments/till-counts", new { warehouseId = shop, counted }));

    private async Task PaidAsync(Guid invoice, string amount, string method) =>
        await _sales.TrackedAsync(async () => await CreatedAsync(_sales.PostJsonAsync(
            "/api/payments/payments",
            new { invoiceId = invoice, amount, method, paymentDate = _sales.Today, warehouseId = method == "cash" ? _shop : (Guid?)null })));

    private async Task<JsonElement> ReadAsync(string query)
    {
        var response = await _sales.Client.GetAsync(Route + query, Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        return JsonDocument.Parse(body).RootElement;
    }

    private static string Field(JsonElement element, string name) => element.GetProperty(name).GetString()!;

    private static List<(int Number, string Key, string Documents, string Journal, string Difference, bool Matches)> Checks(JsonElement view) =>
    [
        .. view.GetProperty("checks").EnumerateArray().Select(check => (
            check.GetProperty("number").GetInt32(),
            Field(check, "key"),
            Field(check, "documents"),
            Field(check, "journal"),
            Field(check, "difference"),
            check.GetProperty("matches").GetBoolean())),
    ];
}
