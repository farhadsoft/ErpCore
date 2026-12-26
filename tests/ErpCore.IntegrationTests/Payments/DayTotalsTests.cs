using System.Net;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// The money of one date: by its own date and not by when it was typed, each method apart, an undo apart from what it takes back, and
/// split by who recorded it at which till.
/// </summary>
public sealed class DayTotalsTests(PostgresFixture postgres, RefundHost host) : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private RefundCompany _company = null!;

    private static DateOnly Yesterday => Today.AddDays(-1);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _company = await OpenAsync(host, "daytotal");
    }

    public async ValueTask DisposeAsync()
    {
        host.Reads.Change = null;
        await _company.DisposeAsync();
    }

    [Fact]
    public async Task Money_dated_yesterday_is_in_yesterdays_total_and_not_in_todays()
    {
        var payment = await _company.PaidAsync(await _company.InvoiceAsync(), "30.00", Yesterday);
        var owed = await _company.OwedInvoiceAsync();
        var refund = Id(await CreatedAsync(_company.RefundAsync(owed, "20.00", "bank", Yesterday)));

        var today = await DayAsync(Today);
        AssertFigures(today, "bank", "0.00", "0.00", 0, "0.00", "0.00");
        Assert.Empty(Items(today, "rows"));
        Assert.Empty(Items(today, "people"));

        var yesterday = await DayAsync(Yesterday);
        AssertFigures(yesterday, "bank", "30.00", "20.00", 0, "0.00", "10.00");
        AssertIds([payment, refund], yesterday, "rows");
    }

    [Fact]
    public async Task The_methods_stand_apart_and_money_given_back_lowers_the_result()
    {
        await _company.PaidAsync(await _company.InvoiceAsync(), "100.00", Today, "cash");
        var second = await _company.InvoiceAsync();
        await _company.PaidAsync(second, "30.00", Today, "card");
        await _company.PaidAsync(second, "20.00", Today);
        var owed = await _company.OwedInvoiceAsync();
        var cashBack = Id(await CreatedAsync(_company.RefundAsync(owed, "40.00", "cash")));
        await CreatedAsync(_company.RefundAsync(owed, "10.00", "card", Today));

        // No date asks for the company's today.
        var day = await _company.ReadAsync("/api/payments/day-totals");

        Assert.Equal(Text(Today), day.GetProperty("date").GetString());
        Assert.Equal("PLN", day.GetProperty("currency").GetString());
        AssertFigures(day, "cash", "100.00", "40.00", 0, "0.00", "60.00");
        AssertFigures(day, "card", "30.00", "10.00", 0, "0.00", "20.00");
        AssertFigures(day, "bank", "20.00", "0.00", 0, "0.00", "20.00");

        var row = Items(day, "rows").Single(item => Id(item) == cashBack);
        Assert.Equal("refund", row.GetProperty("kind").GetString());
        Assert.Equal("-40.00", row.GetProperty("amount").GetString());
        Assert.Equal("cash", row.GetProperty("method").GetString());
        Assert.Equal(owed.Id, row.GetProperty("invoiceId").GetGuid());
        Assert.Equal(_company.Shop, row.GetProperty("warehouseId").GetGuid());
    }

    [Fact]
    public async Task A_till_shows_its_own_money_and_the_whole_company_also_what_has_no_till()
    {
        var second = await SecondShopAsync();
        var first = await _company.InvoiceAsync();
        var other = await _company.InvoiceAsync(second);
        var firstToday = await _company.PaidAsync(first, "10.00", Today, "cash");
        var firstEarlier = await _company.PaidAsync(first, "11.00", Yesterday, "cash");
        var otherToday = await _company.PaidAsync(other, "20.00", Today, "cash");
        var otherEarlier = await _company.PaidAsync(other, "21.00", Yesterday, "cash");

        var firstOwed = await _company.OwedInvoiceAsync();
        var otherOwed = await _company.OwedInvoiceAsync(second);
        var firstBack = Id(await CreatedAsync(_company.RefundAsync(firstOwed, "1.00", "cash")));
        var firstBackEarlier = Id(await CreatedAsync(_company.RefundAsync(firstOwed, "2.00", "bank", Yesterday)));
        var otherBack = Id(await CreatedAsync(_company.RefundAsync(otherOwed, "3.00", "cash")));
        var otherBackEarlier = Id(await CreatedAsync(_company.RefundAsync(otherOwed, "4.00", "bank", Yesterday)));

        host.Reads.Change = (info, _) => info.InvoiceId == first.Id ? info with { WarehouseId = null } : info;
        var noTill = await CreatedAsync(_company.PayAsync(first, "5.00", "bank", Today));
        Assert.Equal(JsonValueKind.Null, noTill.GetProperty("warehouseId").ValueKind);

        var secondDay = await DayAsync(Today, second);
        AssertFigures(secondDay, "cash", "20.00", "3.00", 0, "0.00", "17.00");
        AssertFigures(secondDay, "bank", "0.00", "0.00", 0, "0.00", "0.00");
        AssertIds([otherToday, otherBack], secondDay, "rows");
        AssertContains([otherEarlier, otherBackEarlier], [firstEarlier, firstBackEarlier], secondDay);

        var firstDay = await DayAsync(Today, _company.Shop);
        AssertFigures(firstDay, "cash", "10.00", "1.00", 0, "0.00", "9.00");
        AssertIds([firstToday, firstBack], firstDay, "rows");

        var all = await DayAsync(Today);
        AssertFigures(all, "cash", "30.00", "4.00", 0, "0.00", "26.00");
        AssertFigures(all, "bank", "5.00", "0.00", 0, "0.00", "5.00");
        AssertIds([firstToday, firstBack, otherToday, otherBack, Id(noTill)], all, "rows");
        AssertContains([firstEarlier, firstBackEarlier, otherEarlier, otherBackEarlier], [firstToday, firstBack, otherToday, otherBack], all);

        var unknown = await DayAsync(Today, Guid.NewGuid());
        AssertFigures(unknown, "cash", "0.00", "0.00", 0, "0.00", "0.00");
        Assert.Empty(Items(unknown, "rows"));
        Assert.Empty(Items(unknown, "otherDate"));
    }

    [Fact]
    public async Task An_invoice_paid_at_another_shops_till_counts_at_that_till()
    {
        var second = await SecondShopAsync();
        var payment = await _company.PaidAsync(await _company.InvoiceAsync(), "15.00", Today, "cash", second);

        var atTill = await DayAsync(Today, second);
        AssertFigures(atTill, "cash", "15.00", "0.00", 0, "0.00", "15.00");
        AssertIds([payment], atTill, "rows");
        Assert.Equal(second, Assert.Single(Items(atTill, "people")).GetProperty("warehouseId").GetGuid());
        Assert.Empty(Items(await DayAsync(Today, _company.Shop), "rows"));
    }

    [Fact]
    public async Task What_was_entered_today_for_another_date_is_listed_apart()
    {
        var (seller, user) = await _company.MemberAsync("seller", "Sales");
        var invoice = await _company.InvoiceAsync();
        var earlier = Id(await PaidByAsync(seller, invoice, "12.00", "cash", Yesterday));
        var today = Id(await PaidByAsync(seller, invoice, "13.00", "cash", Today));

        var day = await DayAsync(Today);

        AssertIds([today], day, "rows");
        var other = Assert.Single(Items(day, "otherDate"));
        Assert.Equal(earlier, Id(other));
        Assert.Equal(Text(Yesterday), other.GetProperty("date").GetString());
        Assert.Equal(user, other.GetProperty("createdBy").GetGuid());
        Assert.Equal(_company.Shop, other.GetProperty("warehouseId").GetGuid());
        AssertFigures(day, "cash", "13.00", "0.00", 0, "0.00", "13.00");
        AssertFigures(await DayAsync(Yesterday), "cash", "12.00", "0.00", 0, "0.00", "12.00");
    }

    [Fact]
    public async Task The_day_begins_and_ends_at_the_companys_midnight()
    {
        // Midnight in Baku is 20:00 UTC, half an hour before the host's clock.
        await _company.SetTimeZoneAsync("Asia/Baku");
        var invoice = await _company.InvoiceAsync();
        var owed = await _company.OwedInvoiceAsync();
        var clock = host.Harness.Clock;
        Guid midnight, midnightBack, later;
        clock.Advance(TimeSpan.FromMinutes(-30));
        try
        {
            Assert.Equal(new TimeOnly(20, 0), TimeOnly.FromDateTime(clock.UtcNow.UtcDateTime));
            midnight = await _company.PaidAsync(invoice, "10.00", Today.AddDays(-3));
            midnightBack = Id(await CreatedAsync(_company.RefundAsync(owed, "5.00", "bank", Today.AddDays(-3))));
            clock.Advance(TimeSpan.FromHours(2));
            try
            {
                later = await _company.PaidAsync(invoice, "20.00", Today.AddDays(-3));
                Assert.Equal(Text(Today.AddDays(1)), (await _company.ReadAsync("/api/payments/day-totals")).GetProperty("date").GetString());
            }
            finally
            {
                clock.Advance(TimeSpan.FromHours(-2));
            }
        }
        finally
        {
            clock.Advance(TimeSpan.FromMinutes(30));
        }

        Assert.Empty(Items(await DayAsync(Today), "otherDate"));
        AssertContains([midnight, midnightBack, later], [], await DayAsync(Today.AddDays(1)));
    }

    [Fact]
    public async Task People_are_split_by_who_and_which_till_and_add_up_to_the_totals()
    {
        var second = await SecondShopAsync();
        var (one, userOne) = await _company.MemberAsync("seller-one", "Sales");
        var (two, userTwo) = await _company.MemberAsync("seller-two", "Sales");
        // A seller gives cash back only up to the cash that was taken on the invoice (decision 159).
        var owed = await _company.OwedInvoiceAsync(paidBy: "cash");
        await CreatedAsync(RefundAsync(one, owed, "10.00", "cash"));
        await CreatedAsync(RefundAsync(one, owed, "20.00", "cash", till: second));
        await CreatedAsync(RefundAsync(two, owed, "30.00", "cash"));

        var day = await DayAsync(Today);

        var people = Items(day, "people");
        Assert.Equal(3, people.Count);
        AssertFigures(Person(people, userOne, _company.Shop), "cash", "0.00", "10.00", 0, "0.00", "-10.00");
        AssertFigures(Person(people, userOne, second), "cash", "0.00", "20.00", 0, "0.00", "-20.00");
        AssertFigures(Person(people, userTwo, _company.Shop), "cash", "0.00", "30.00", 0, "0.00", "-30.00");
        AssertFigures(day, "cash", "0.00", "60.00", 0, "0.00", "-60.00");
    }

    [Fact]
    public async Task An_undo_stands_apart_and_moves_the_result_the_other_way()
    {
        var payment = await _company.PaidAsync(await _company.InvoiceAsync(), "50.00", Today, "cash");
        var owed = await _company.OwedInvoiceAsync();
        var refund = Id(await CreatedAsync(_company.RefundAsync(owed, "30.00", "card", Today)));

        var undo = Id(await CreatedAsync(_company.UndoAsync(payment, Today)));
        await CreatedAsync(_company.UndoRefundAsync(refund, Today));

        var day = await DayAsync(Today);
        AssertFigures(day, "cash", "50.00", "0.00", 1, "-50.00", "0.00");
        AssertFigures(day, "card", "0.00", "30.00", 1, "30.00", "0.00");
        Assert.Equal(
            ["payment", "payment_undo", "refund", "refund_undo"],
            Items(day, "rows").Select(row => row.GetProperty("kind").GetString()!).Order(StringComparer.Ordinal));
        Assert.Equal(payment, Items(day, "rows").Single(row => Id(row) == undo).GetProperty("reversesId").GetGuid());
    }

    [Fact]
    public async Task An_undo_entered_today_for_yesterday_belongs_to_yesterday()
    {
        var payment = await _company.PaidAsync(await _company.InvoiceAsync(), "50.00", Yesterday, "cash");
        var undo = Id(await CreatedAsync(_company.UndoAsync(payment, Yesterday)));

        var today = await DayAsync(Today);
        AssertContains([payment, undo], [], today);
        AssertFigures(today, "cash", "0.00", "0.00", 0, "0.00", "0.00");
        AssertFigures(await DayAsync(Yesterday), "cash", "50.00", "0.00", 1, "-50.00", "0.00");
    }

    [Fact]
    public async Task The_undo_of_a_card_payment_and_refund_is_in_the_total_of_their_till()
    {
        var second = await SecondShopAsync();
        var payment = await _company.PaidAsync(await _company.InvoiceAsync(), "50.00", Yesterday, "card", second);
        var owed = await _company.OwedInvoiceAsync();
        var refund = Id(await CreatedAsync(_company.RefundAsync(owed, "30.00", "card", Yesterday, second)));

        await CreatedAsync(_company.UndoAsync(payment, Today));
        AssertFigures(await DayAsync(Today, second), "card", "0.00", "0.00", 1, "-50.00", "-50.00");

        await CreatedAsync(_company.UndoRefundAsync(refund, Today));
        AssertFigures(await DayAsync(Today, second), "card", "0.00", "0.00", 2, "-20.00", "-20.00");
    }

    [Fact]
    public async Task An_undo_counts_for_who_undid_and_the_refund_stays_with_its_seller()
    {
        var (seller, sellerId) = await _company.MemberAsync("seller", "Sales");
        var (accountant, accountantId) = await _company.MemberAsync("accountant", "Accountant");
        var refund = Id(await CreatedAsync(RefundAsync(seller, await _company.OwedInvoiceAsync(paidBy: "cash"), "40.00", "cash")));
        await CreatedAsync(UndoRefundAsync(accountant, refund, Today));

        var day = await DayAsync(Today);

        var people = Items(day, "people");
        Assert.Equal(2, people.Count);
        AssertFigures(Person(people, sellerId, _company.Shop), "cash", "0.00", "40.00", 0, "0.00", "-40.00");
        AssertFigures(Person(people, accountantId, _company.Shop), "cash", "0.00", "0.00", 1, "40.00", "40.00");
        AssertFigures(day, "cash", "0.00", "40.00", 1, "40.00", "0.00");
    }

    [Fact]
    public async Task Another_companys_money_is_absent()
    {
        await _company.PaidAsync(await _company.InvoiceAsync(), "10.00", Today, "cash");
        await CreatedAsync(_company.RefundAsync(await _company.OwedInvoiceAsync(), "20.00", "cash"));

        await using var stranger = await OpenAsync(host, "daytotal-stranger");
        var day = await stranger.ReadAsync($"/api/payments/day-totals?date={Text(Today)}");

        AssertFigures(day, "cash", "0.00", "0.00", 0, "0.00", "0.00");
        Assert.Empty(Items(day, "rows"));
        Assert.Empty(Items(day, "otherDate"));
    }

    [Fact]
    public async Task Without_the_right_to_read_payments_there_is_no_total()
    {
        var (browser, _) = await _company.MemberAsync("storekeeper", "Warehouse");

        Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("/api/payments/day-totals", Ct)).StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("2026-02-30")]
    [InlineData("24.12.2026")]
    [InlineData("1999-12-31")]
    [InlineData("2101-01-01")]
    [InlineData("9999-12-31")]
    public async Task A_date_that_is_unreadable_or_out_of_range_is_refused(string date) =>
        await RefusedAsync(
            _company.Sales.Client.GetAsync($"/api/payments/day-totals?date={date}", Ct),
            HttpStatusCode.BadRequest,
            "payments.date_invalid");

    [Theory]
    [InlineData("2000-01-01")]
    [InlineData("2100-12-31")]
    public async Task The_first_and_last_date_of_the_range_are_answered(string date) =>
        Assert.Equal(date, (await _company.ReadAsync($"/api/payments/day-totals?date={date}")).GetProperty("date").GetString());

    private Task<JsonElement> DayAsync(DateOnly date, Guid? till = null) =>
        _company.ReadAsync($"/api/payments/day-totals?date={Text(date)}{(till is { } id ? $"&warehouseId={id}" : string.Empty)}");

    private async Task<Guid> SecondShopAsync()
    {
        var second = await _company.Sales.CreateWarehouseAsync("SECOND");
        await _company.Sales.TrackedAsync(() => _company.Sales.ReceiveAsync(second, _company.Product, 100m, 10.00m));
        return second;
    }

    private static Task<JsonElement> PaidByAsync(HttpClient browser, PostedInvoice invoice, string amount, string method, DateOnly date) =>
        CreatedAsync(BffHarness.PostJsonAsync(
            browser,
            "/api/payments/payments",
            new { invoiceId = invoice.Id, amount, method, paymentDate = Text(date) }));

    private static Guid Id(JsonElement row) => row.GetProperty("id").GetGuid();

    private static List<JsonElement> Items(JsonElement day, string list) => [.. day.GetProperty(list).EnumerateArray()];

    private static JsonElement Person(List<JsonElement> people, Guid user, Guid till) =>
        people.Single(person => person.GetProperty("createdBy").GetGuid() == user && person.GetProperty("warehouseId").GetGuid() == till);

    private static void AssertIds(Guid[] expected, JsonElement day, string list) =>
        Assert.Equal(expected.Order(), Items(day, list).Select(Id).Order());

    /// <summary>The invoices that owe money bring payments of their own into the list, so it is asked for these rows and not for all.</summary>
    private static void AssertContains(Guid[] present, Guid[] absent, JsonElement day)
    {
        var ids = Items(day, "otherDate").Select(Id).ToList();
        Assert.All(present, id => Assert.Contains(id, ids));
        Assert.All(absent, id => Assert.DoesNotContain(id, ids));
    }

    private static void AssertFigures(JsonElement of, string method, string taken, string back, int undos, string undone, string result)
    {
        var figures = of.GetProperty(method);
        Assert.Equal(
            (taken, back, undos, undone, result),
            (figures.GetProperty("in").GetString()!,
                figures.GetProperty("back").GetString()!,
                figures.GetProperty("undone").GetProperty("count").GetInt32(),
                figures.GetProperty("undone").GetProperty("amount").GetString()!,
                figures.GetProperty("result").GetString()!));
    }
}
