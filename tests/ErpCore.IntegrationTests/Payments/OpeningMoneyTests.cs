using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>The day a company starts, the cash and the bank money it had then, and what is refused before that day.</summary>
public sealed class OpeningMoneyTests(PostgresFixture postgres, RefundHost host) : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private const string EarlierRows = "payments.start_has_earlier_rows";

    private const string BeforeStart = "payments.before_start_date";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await host.EnsureStartedAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Theory]
    [InlineData("cash", "221", "Kassanın ilkin qalığı")]
    [InlineData("bank", "223", "Bankın ilkin qalığı")]
    public async Task An_opening_figure_is_booked_against_the_opening_balances_and_its_reversal_on_the_same_day(string method, string account, string text)
    {
        await using var company = SalesHarness.OnHost(host.Harness, "opening-books", "AZ", "AZN", taxId: "1400057421");
        await company.InitializeAsync();
        var day = Today.AddDays(-9);
        await company.StartedAsync(day);

        var opening = await company.OpenedAsync("120.50", method);
        Assert.Equal([$"{account} 120.50 {Text(day)} {text}", $"000 -120.50 {Text(day)} {text}"], await BookedAsync(company, "payments.opening", opening));

        var undo = await company.OpeningUndoneAsync(opening);
        Assert.Equal(("-120.50", Text(day)), (undo.GetProperty("amount").GetString(), undo.GetProperty("date").GetString()));
        Assert.Equal(
            [$"000 120.50 {Text(day)} Storno: {text}", $"{account} -120.50 {Text(day)} Storno: {text}"],
            await BookedAsync(company, "payments.opening_reversal", undo.GetProperty("id").GetGuid()));
    }

    [Fact]
    public async Task A_figure_is_entered_once_and_again_only_after_it_was_reversed()
    {
        await using var company = await OpenAsync(host, "opening-once");
        var sales = company.Sales;
        await sales.MapOpeningsAsync();
        await sales.StartedAsync(Today);
        var first = await sales.OpenedAsync("10.00", shop: company.Shop, date: Today);

        await RefusedAsync(sales.OpeningAsync("11.00", shop: company.Shop, date: Today), HttpStatusCode.Conflict, "payments.opening_exists");
        await sales.OpeningUndoneAsync(first);
        await RefusedAsync(TillCalls.UndoOpeningAsync(sales.Client, first), HttpStatusCode.Conflict, "payments.already_reversed");
        await RefusedAsync(TillCalls.UndoOpeningAsync(sales.Client, Guid.CreateVersion7()), HttpStatusCode.NotFound, "payments.opening_not_found");
        await sales.OpenedAsync("11.00", shop: company.Shop, date: Today);

        var read = await company.ReadAsync(TillCalls.Openings);
        Assert.Equal(Text(Today), read.GetProperty("startDate").GetString());
        Assert.Equal(
            [("11.00", "posted"), ("-10.00", "posted"), ("10.00", "posted")],
            read.GetProperty("rows").EnumerateArray().Select(row => (row.GetProperty("amount").GetString()!, row.GetProperty("books").GetString()!)));
        Assert.Equal("11.00", (await company.ReadAsync("/api/payments/tills")).GetProperty("total").GetString());
    }

    [Fact]
    public async Task An_empty_till_starts_with_zero_which_the_ledger_never_hears_of()
    {
        await using var company = await OpenAsync(host, "opening-zero");
        var sales = company.Sales;
        await sales.StartedAsync(Today.AddDays(-5));
        var opening = await sales.OpenedAsync("0.00", shop: company.Shop, date: Today.AddDays(-4));

        Assert.Empty(await BookedAsync(sales, "payments.opening", opening));
        var row = Assert.Single((await company.ReadAsync(TillCalls.Openings)).GetProperty("rows").EnumerateArray());
        Assert.Equal("posted", row.GetProperty("books").GetString());
        await RefusedAsync(sales.OpeningAsync("0.00", shop: company.Shop, date: Today), HttpStatusCode.Conflict, "payments.opening_exists");
        await RefusedAsync(sales.ExpenseAsync(Text(Today.AddDays(-5)), shop: company.Shop), HttpStatusCode.BadRequest, BeforeStart);

        await sales.OpeningUndoneAsync(opening);
        await CreatedAsync(sales.ExpenseAsync(Text(Today.AddDays(-5)), shop: company.Shop));
    }

    [Fact]
    public async Task An_opening_needs_the_companys_date_and_a_day_from_it_until_today()
    {
        await using var company = await OpenAsync(host, "opening-date");
        var sales = company.Sales;
        var start = Today.AddDays(-5);
        await RefusedAsync(
            sales.OpeningAsync("1.00", shop: company.Shop, date: Today), HttpStatusCode.Conflict, "payments.start_date_missing");
        await RefusedAsync(sales.StartAsync(Today.AddDays(1)), HttpStatusCode.BadRequest, "payments.date_future");
        await sales.StartedAsync(start);

        await RefusedAsync(
            sales.OpeningAsync("1.00", shop: company.Shop, date: start.AddDays(-1)), HttpStatusCode.BadRequest, "payments.opening_date_invalid");
        await RefusedAsync(
            sales.OpeningAsync("1.00", shop: company.Shop, date: Today.AddDays(1)), HttpStatusCode.BadRequest, "payments.date_future");
        await RefusedAsync(sales.OpeningAsync("1.00", shop: company.Shop), HttpStatusCode.BadRequest, "payments.date_invalid");
        await RefusedAsync(
            sales.OpeningAsync("1.00", "bank", date: start.AddDays(1)), HttpStatusCode.BadRequest, "payments.opening_date_invalid");
        await RefusedAsync(sales.OpeningAsync("1.00", "card"), HttpStatusCode.BadRequest, "payments.method_invalid");
        await RefusedAsync(sales.OpeningAsync("-1.00", "bank"), HttpStatusCode.BadRequest, "payments.amount_invalid");
        await RefusedAsync(sales.OpeningAsync("1.250", "bank"), HttpStatusCode.BadRequest, "payments.amount_mark");

        // With two shops the figure has to say whose till it is.
        await sales.CreateWarehouseAsync("SHOPB");
        await RefusedAsync(sales.OpeningAsync("1.00", date: start), HttpStatusCode.BadRequest, "payments.till_required");
        Assert.Empty((await company.ReadAsync(TillCalls.Openings)).GetProperty("rows").EnumerateArray());
    }

    [Theory]
    [InlineData("bank expense")]
    [InlineData("card payment")]
    [InlineData("receipt")]
    public async Task The_companys_date_waits_for_nothing_earlier_and_then_keeps_it_out(string row)
    {
        await using var company = await OpenAsync(host, "start-company");
        var sales = company.Sales;
        var day = Today.AddDays(-6);
        var invoice = await company.InvoiceAsync();
        Func<Task<HttpResponseMessage>> write = row switch
        {
            "bank expense" => () => sales.ExpenseAsync(Text(day), method: "bank"),
            "card payment" => () => company.PayAsync(invoice, "10.00", "card", day),
            _ => () => sales.PostJsonAsync(
                "/api/inventory/receipts",
                new
                {
                    warehouseId = company.Shop,
                    documentDate = Text(day),
                    lines = new[] { new { productId = company.Product, quantity = "1", unitCost = "10" } },
                }),
        };
        await CreatedAsync(write());

        var refused = await sales.StartAsync(day.AddDays(1));
        Assert.Equal((HttpStatusCode.Conflict, EarlierRows), (refused.StatusCode, await SalesHarness.CodeOf(refused)));
        Assert.Contains(Text(day), await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        await sales.StartedAsync(day);
        await CreatedAsync(write());
        await sales.StartedAsync(day.AddDays(-1));
        var start = day.AddDays(-1);
        day = day.AddDays(-2);
        var early = await write();
        var problem = await early.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(
            (HttpStatusCode.BadRequest, BeforeStart, Text(start)),
            (early.StatusCode, problem.GetProperty("code").GetString(), problem.GetProperty("startDate").GetString()));
    }

    [Fact]
    public async Task Cash_follows_the_date_of_the_till_it_moves_and_the_bank_the_companys()
    {
        await using var company = await OpenAsync(host, "start-tills");
        var sales = company.Sales;
        var second = await sales.CreateWarehouseAsync("SHOPB");
        var invoice = await company.InvoiceAsync();
        await sales.StartedAsync(Today.AddDays(-9));
        await sales.OpenedAsync("100.00", shop: company.Shop, date: Today.AddDays(-2));
        await sales.OpenedAsync("100.00", shop: second, date: Today.AddDays(-4));
        var day = Today.AddDays(-3);

        await RefusedAsync(company.PayAsync(invoice, "1.00", "cash", day), HttpStatusCode.BadRequest, BeforeStart);
        await RefusedAsync(sales.ExpenseAsync(Text(day), shop: company.Shop), HttpStatusCode.BadRequest, BeforeStart);

        await CreatedAsync(company.PayAsync(invoice, "1.00", "cash", day, second));
        await CreatedAsync(sales.ExpenseAsync(Text(day), shop: second));

        await CreatedAsync(company.PayAsync(invoice, "1.00", "bank", day));
        await RefusedAsync(company.PayAsync(invoice, "1.00", "bank", Today.AddDays(-10)), HttpStatusCode.BadRequest, BeforeStart);
    }

    [Fact]
    public async Task A_bank_refund_is_not_dated_before_the_companys_day()
    {
        await using var company = await OpenAsync(host, "start-refund");

        // Paid in cash: the till's row does not hold back the company's date, and money can go back by bank from the day it came.
        var invoice = await company.InvoiceAsync();
        await company.PaidAsync(invoice, "100.00", Today.AddDays(-5), "cash");
        await company.CreditAsync(invoice, 4, Today.AddDays(-5));
        await company.Sales.StartedAsync(Today.AddDays(-3));

        await RefusedAsync(company.RefundAsync(invoice, "1.00", "bank", Today.AddDays(-4)), HttpStatusCode.BadRequest, BeforeStart);
        await CreatedAsync(company.RefundAsync(invoice, "1.00", "bank", Today.AddDays(-3)));
    }

    [Fact]
    public async Task A_till_starts_after_a_row_only_when_the_row_was_taken_back_before_that_day()
    {
        await using var company = await OpenAsync(host, "start-undone");
        var sales = company.Sales;
        await sales.MapExpensesAsync();
        await sales.StartedAsync(Today.AddDays(-9));
        var expense = await sales.SpentAsync(Text(Today.AddDays(-6)), shop: company.Shop);
        await RefusedAsync(sales.OpeningAsync("1.00", shop: company.Shop, date: Today.AddDays(-4)), HttpStatusCode.Conflict, EarlierRows);
        await sales.TrackedAsync(() => CreatedAsync(sales.UndoExpenseAsync(expense, Text(Today.AddDays(-5)))));

        // On the day of the undo the money was still out.
        await RefusedAsync(sales.OpeningAsync("1.00", shop: company.Shop, date: Today.AddDays(-5)), HttpStatusCode.Conflict, EarlierRows);
        await sales.OpenedAsync("1.00", shop: company.Shop, date: Today.AddDays(-4));
        Assert.Equal("1.00", (await company.ReadAsync("/api/payments/tills")).GetProperty("total").GetString());
    }

    [Fact]
    public async Task Cash_of_a_till_from_before_the_companys_day_is_undone_before_the_till_starts()
    {
        await using var company = await OpenAsync(host, "start-till-first");
        var sales = company.Sales;
        await sales.MapExpensesAsync();
        var expense = await sales.SpentAsync(Text(Today.AddDays(-6)), shop: company.Shop);
        await sales.StartedAsync(Today.AddDays(-3));

        // Neither the row's day, before the company's, nor any later one could be chosen.
        await RefusedAsync(sales.OpeningAsync("1.00", shop: company.Shop, date: Today.AddDays(-6)), HttpStatusCode.BadRequest, "payments.opening_date_invalid");
        using var refused = await sales.OpeningAsync("1.00", shop: company.Shop, date: Today.AddDays(-3));
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(
            (HttpStatusCode.Conflict, "payments.till_earlier_than_company", Text(Today.AddDays(-6))),
            (refused.StatusCode, problem.GetProperty("code").GetString(), problem.GetProperty("earliest").GetString()));

        // The day the refusal names is the one to undo, with a date before the till's first day.
        await sales.TrackedAsync(() => CreatedAsync(sales.UndoExpenseAsync(expense, Text(Today.AddDays(-6)))));
        await sales.OpenedAsync("1.00", shop: company.Shop, date: Today.AddDays(-3));
    }

    [Fact]
    public async Task The_companys_date_moves_only_while_no_figure_relies_on_it()
    {
        await using var company = await OpenAsync(host, "start-moves");
        var sales = company.Sales;
        await sales.MapOpeningsAsync();
        await sales.StartedAsync(Today.AddDays(-3));
        var bank = await sales.OpenedAsync("5.00", "bank");
        await RefusedAsync(sales.StartAsync(Today.AddDays(-4)), HttpStatusCode.Conflict, "payments.start_date_in_use");
        await sales.StartedAsync(Today.AddDays(-3));

        await sales.OpeningUndoneAsync(bank);
        var till = await sales.OpenedAsync("5.00", shop: company.Shop, date: Today.AddDays(-3));
        await RefusedAsync(sales.StartAsync(Today.AddDays(-2)), HttpStatusCode.Conflict, "payments.start_date_in_use");
        await sales.StartedAsync(Today.AddDays(-4));

        await sales.OpeningUndoneAsync(till);
        await sales.StartedAsync(Today.AddDays(-2));
        await sales.OpenedAsync("6.00", "bank");
        await sales.OpenedAsync("6.00", shop: company.Shop, date: Today.AddDays(-2));
    }

    [Fact]
    public async Task A_figure_in_the_closed_period_is_neither_entered_nor_reversed()
    {
        await using var company = await OpenAsync(host, "opening-closed");
        var sales = company.Sales;
        await sales.MapOpeningsAsync();
        await sales.StartedAsync(Today.AddDays(-5));
        var till = await sales.OpenedAsync("5.00", shop: company.Shop, date: Today.AddDays(-5));
        await CloseAsync(Today.AddDays(-5));

        await RefusedAsync(sales.OpeningAsync("5.00", "bank"), HttpStatusCode.BadRequest, "identity.period_closed");
        await RefusedAsync(TillCalls.UndoOpeningAsync(sales.Client, till), HttpStatusCode.BadRequest, "identity.period_closed");

        await CloseAsync(Today.AddDays(-6));
        await sales.OpenedAsync("5.00", "bank");
        await sales.OpeningUndoneAsync(till);

        async Task CloseAsync(DateOnly until) => Assert.Equal(
            HttpStatusCode.NoContent,
            (await sales.PutJsonAsync("/api/identity/company/closed-until", new { closedUntil = Text(until) })).StatusCode);
    }

    [Theory]
    [InlineData("Accountant", HttpStatusCode.OK)]
    [InlineData("Sales", HttpStatusCode.Forbidden)]
    public async Task Only_an_administrator_sets_the_date_and_the_figures(string role, HttpStatusCode reads)
    {
        await using var company = await OpenAsync(host, "opening-rights");
        await company.Sales.StartedAsync(Today.AddDays(-1));
        var opening = await company.Sales.OpenedAsync("5.00", "bank");
        var (member, _) = await company.MemberAsync("opening-member", role);

        foreach (var path in new[] { "/api/payments/tills", "/api/payments/tills/today", TillCalls.Openings })
        {
            Assert.Equal((path, reads), (path, (await member.GetAsync(path, Ct)).StatusCode));
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await BffHarness.PutJsonAsync(member, TillCalls.StartDate, new { date = Text(Today) })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await TillCalls.OpeningAsync(member, "5.00", shop: company.Shop, date: Today)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await TillCalls.UndoOpeningAsync(member, opening)).StatusCode);
        Assert.Single((await company.ReadAsync(TillCalls.Openings)).GetProperty("rows").EnumerateArray());
    }

    [Fact]
    public async Task An_advance_is_refused_when_the_companys_day_moved_back_before_the_start()
    {
        await using var sales = SalesHarness.OnHost(host.Harness, "start-zone");
        await sales.InitializeAsync();
        await sales.StopVatAsync(Text(Today));
        var order = await sales.AdvanceOrderAsync(
            await sales.CreateCustomerAsync(), await sales.CreateWarehouseAsync(), await sales.CreateProductAsync("S-1", kind: "service", vatRate: "np"), date: Text(Today));

        // At 20:30 UTC Baku already has the next day; after the change the company's today is the day before its start.
        await SetTimeZoneAsync("Asia/Baku");
        await sales.StartedAsync(Today.AddDays(1));
        await SetTimeZoneAsync("Europe/Warsaw");

        await RefusedAsync(sales.TakeAsync(order, "1.00"), HttpStatusCode.BadRequest, BeforeStart);

        async Task SetTimeZoneAsync(string timeZone) =>
            Assert.True((await sales.PutJsonAsync("/api/identity/company/time-zone", new { timeZone })).IsSuccessStatusCode);
    }

    [Fact]
    public async Task A_figure_the_ledger_refused_is_posted_once_by_the_retry_and_cannot_be_reversed_before()
    {
        await using var company = await OpenAsync(host, "opening-retry");
        var sales = company.Sales;
        await sales.StartedAsync(Today);
        await sales.UnmapAsync("opening_balance");
        var opening = await sales.OpenedAsync("5.00", "bank");
        Assert.Empty(await BookedAsync(sales, "payments.opening", opening));
        Assert.Equal("failed", Books(await company.ReadAsync(TillCalls.Openings)));
        await RefusedAsync(TillCalls.UndoOpeningAsync(sales.Client, opening), HttpStatusCode.Conflict, "payments.original_not_booked");

        await sales.MapOpeningsAsync();
        var failure = Assert.Single((await company.ReadAsync("/api/ledger/posting-failures")).EnumerateArray());
        var retry = $"/api/ledger/posting-failures/{failure.GetProperty("id").GetGuid()}/retry";
        var retried = await sales.PostJsonAsync(retry, new { });
        Assert.True(retried.StatusCode == HttpStatusCode.OK, await retried.Content.ReadAsStringAsync(Ct));
        _ = await sales.PostJsonAsync(retry, new { });

        Assert.Equal(2, (await BookedAsync(sales, "payments.opening", opening)).Count);
        Assert.Equal("posted", Books(await company.ReadAsync(TillCalls.Openings)));
        await sales.OpeningUndoneAsync(opening);

        static string? Books(JsonElement read) => Assert.Single(read.GetProperty("rows").EnumerateArray()).GetProperty("books").GetString();
    }

    /// <summary>What a source posted: account, debit less credit, date and text of each line, debit first.</summary>
    private async Task<List<string>> BookedAsync(SalesHarness company, string sourceType, Guid source)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.StringsAsync(
            owner,
            string.Create(CultureInfo.InvariantCulture, $"""
             SELECT l.account_code || ' ' || (l.debit - l.credit)::text || ' ' || e.date::text || ' ' || e.description
               FROM ledger.journal_lines l JOIN ledger.journal_entries e ON e.id = l.entry_id
              WHERE e.tenant_id = '{company.Tenant.Value}' AND e.source_type = '{sourceType}' AND e.source_event_id = '{source}'
              ORDER BY l.debit DESC
             """),
            Ct);
    }
}
