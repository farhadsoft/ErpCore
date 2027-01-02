using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// The money of customer orders where money is read: the payment list and its file, the day total, the orders that hold money, and how much
/// cash may be given back (decision 159). An Azerbaijani company that pays no VAT sells 4 pieces at 25.00, so an order is worth 100.00.
/// </summary>
public sealed class OrderAdvanceListTests(PostgresFixture postgres, RefundHost host)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<RefundHost>
{
    private const string CashAboveTaken = "payments.cash_above_taken";

    private SalesHarness _sales = null!;

    private Guid _shop;

    private Guid _customer;

    private Guid _product;

    private string Yesterday => _sales.TodayPlus(-1);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _sales = SalesHarness.OnHost(host.Harness, "advance-list", "AZ", "AZN");
        await _sales.InitializeAsync();
        _shop = await _sales.CreateWarehouseAsync();
        _customer = await _sales.CreateCustomerAsync();
        _product = await _sales.CreateProductAsync(vatRate: "18");
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(_shop, _product, 100m, 10m));
        await _sales.StopVatAsync("2026-01-01");
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task The_payment_list_names_the_order_and_a_list_of_one_invoice_has_no_order_money()
    {
        var order = await OrderAsync();
        var number = await NumberAsync(order);
        var taken = await _sales.TakenAsync(order, "60.00", "cash");
        var givenBack = await _sales.GivenBackAsync(order, "20.00", "card");
        var undo = Guid.Empty;
        await _sales.TrackedAsync(async () => undo = Id(await CreatedAsync(_sales.UndoAdvanceAsync(givenBack))));
        var (invoice, _) = await _sales.UsedAsync(order, "4");

        var rows = await RowsAsync("/api/payments/payments");
        Assert.Equal(
            [
                (undo, "advance_refund_undo", "card", "20.00", givenBack, null, "Typed twice"),
                (givenBack, "advance_refund", "card", "-20.00", null, undo, "Order cancelled"),
                (taken, "advance", "cash", "60.00", (Guid?)null, (Guid?)null, (string?)null),
            ],
            rows.OrderByDescending(row => Id(row)).Select(row => (
                Id(row), Text(row, "kind")!, Text(row, "method")!, Text(row, "amount")!, IdOrNull(row, "reversesId"), IdOrNull(row, "reversedById"), Text(row, "reason"))));
        Assert.All(rows, row => Assert.Equal(
            (order, number, _customer, null, _shop),
            (IdOrNull(row, "orderId")!.Value, Text(row, "orderNumber"), IdOrNull(row, "customerId")!.Value, IdOrNull(row, "invoiceId"), IdOrNull(row, "warehouseId")!.Value)));

        // The invoice was paid from the order's money: no payment of its own, and the order's rows are not its payments.
        Assert.Empty(await RowsAsync($"/api/payments/payments?invoiceId={invoice}"));

        var file = await FileAsync("format=csv");
        Assert.EndsWith(",Order id,Order number,Opening debt id,Old document number,Customer,Opening advance id", file[0], StringComparison.Ordinal);
        Assert.Equal(4, file.Length);
        Assert.All(file[1..], line => Assert.EndsWith($",{order},{number},,,,", line, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_period_of_the_list_and_the_days_go_by_the_date_of_the_row_and_an_undo_outside_it_still_marks_it()
    {
        var order = await OrderAsync();
        var earlier = await _sales.TakenAsync(order, "10.00");
        await DatedAsync("order_advances", earlier, Yesterday);
        var today = await _sales.TakenAsync(order, "5.00");
        var undo = Id(await CreatedAsync(_sales.UndoAdvanceAsync(earlier)));

        var row = Assert.Single(await RowsAsync($"/api/payments/payments?from={Yesterday}&to={Yesterday}"));
        Assert.Equal((earlier, undo), (Id(row), IdOrNull(row, "reversedById")));
        Assert.Equal(
            new[] { today, undo }.Order(), (await RowsAsync($"/api/payments/payments?from={_sales.Today}&to={_sales.Today}")).Select(Id).Order());

        var day = await DayAsync(_sales.Today);
        Assert.Equal(new[] { today, undo }.Order(), Items(day, "rows").Select(Id).Order());
        Assert.Equal(earlier, Id(Assert.Single(Items(day, "otherDate"))));
        AssertFigures(day, "bank", "5.00", "0.00", 1, "-10.00", "-5.00");

        var before = await DayAsync(Yesterday);
        AssertFigures(before, "bank", "10.00", "0.00", 0, "0.00", "10.00");
        Assert.Empty(Items(before, "otherDate"));
    }

    [Fact]
    public async Task The_day_counts_order_money_once_when_it_is_taken_and_names_what_invoices_used_apart()
    {
        var order = await OrderAsync();
        var taken = await _sales.TakenAsync(order, "60.00", "cash");
        await _sales.GivenBackAsync(order, "10.00", "cash");
        await CreatedAsync(_sales.UndoAdvanceAsync(await _sales.GivenBackAsync(order, "7.00", "card")));
        await CreatedAsync(_sales.UndoAdvanceAsync(await _sales.TakenAsync(order, "5.00", "card")));
        AssertUsed(await DayAsync(_sales.Today), "0.00");

        var (_, application) = await _sales.UsedAsync(order, "4");

        var day = await DayAsync(_sales.Today);
        AssertFigures(day, "cash", "60.00", "10.00", 0, "0.00", "50.00");
        AssertFigures(day, "card", "5.00", "7.00", 2, "2.00", "0.00");
        AssertFigures(day, "bank", "0.00", "0.00", 0, "0.00", "0.00");
        Assert.Equal(
            ["advance", "advance", "advance_refund", "advance_refund", "advance_refund_undo", "advance_undo"],
            Items(day, "rows").Select(row => Text(row, "kind")!).Order(StringComparer.Ordinal));
        AssertFigures(Assert.Single(Items(day, "people")), "cash", "60.00", "10.00", 0, "0.00", "50.00");
        AssertUsed(day, "50.00", (order, "50.00"));
        var used = Assert.Single(Items(day.GetProperty("paidFromAdvances"), "orders"));
        Assert.Equal((await NumberAsync(order), _customer), (Text(used, "number"), IdOrNull(used, "customerId")));
        Assert.Equal(await NumberAsync(order), Text(Items(day, "rows").Single(row => Id(row) == taken), "orderNumber"));

        // Used yesterday and taken back today: each day has its own side. On one day the two are nothing.
        await DatedAsync("advance_applications", application, Yesterday);
        await CreatedAsync(_sales.TakeBackAsync(application));
        AssertUsed(await DayAsync(Yesterday), "50.00", (order, "50.00"));
        AssertUsed(await DayAsync(_sales.Today), "-50.00", (order, "-50.00"));
        await DatedAsync("advance_applications", application, _sales.Today);
        AssertUsed(await DayAsync(_sales.Today), "0.00");
        AssertUsed(await DayAsync(Yesterday), "0.00");
    }

    [Fact]
    public async Task A_till_counts_what_went_through_it_and_the_use_belongs_to_the_shop_of_the_order()
    {
        var second = await SecondShopAsync();
        var order = await OrderAsync();
        var atSecond = await _sales.TakenAsync(order, "30.00", "cash", second);
        var earlier = await _sales.TakenAsync(order, "1.00", "cash", second);
        await DatedAsync("order_advances", earlier, Yesterday);
        await _sales.UsedAsync(order, "4");

        var ofSecond = await DayAsync(_sales.Today, second);
        AssertFigures(ofSecond, "cash", "30.00", "0.00", 0, "0.00", "30.00");
        Assert.Equal(atSecond, Id(Assert.Single(Items(ofSecond, "rows"))));
        Assert.Equal(earlier, Id(Assert.Single(Items(ofSecond, "otherDate"))));
        AssertUsed(ofSecond, "0.00");

        var ofShop = await DayAsync(_sales.Today, _shop);
        AssertFigures(ofShop, "cash", "0.00", "0.00", 0, "0.00", "0.00");
        Assert.Empty(Items(ofShop, "rows"));
        Assert.Empty(Items(ofShop, "otherDate"));
        AssertUsed(ofShop, "31.00", (order, "31.00"));
    }

    [Fact]
    public async Task The_orders_that_hold_money_add_up_to_the_advances_account_on_any_date()
    {
        var second = await SecondShopAsync();
        var first = await OrderAsync();
        var used = await OrderAsync();
        var other = await _sales.AdvanceOrderAsync(_customer, second, _product, "4", "25.00");
        var emptied = await OrderAsync();
        var earlier = Guid.Empty;
        await _sales.TrackedAsync(async () => earlier = await _sales.TakenAsync(first, "30.00"));
        await _sales.TrackedAsync(() => _sales.GivenBackAsync(first, "4.00"));
        await _sales.TrackedAsync(() => _sales.TakenAsync(other, "9.00"));
        await _sales.TrackedAsync(() => _sales.TakenAsync(emptied, "3.00"));
        await _sales.TrackedAsync(() => _sales.GivenBackAsync(emptied, "3.00"));
        await _sales.TrackedAsync(() => _sales.TakenAsync(used, "100.00"));
        var draft = await _sales.SoldAsync(used, "3");
        await _sales.TrackedAsync(() => _sales.PostAndReadAsync(draft));

        var held = await HeldAsync(_sales.Client);
        Assert.Equal((_sales.Today, "AZN", "60.00"), (Text(held, "date"), Text(held, "currency"), Text(held, "total")));
        Assert.Equal(
            [(first, "26.00"), (used, "25.00"), (other, "9.00")],
            Items(held, "orders").Select(row => (IdOrNull(row, "orderId")!.Value, Text(row, "amount")!)));
        Assert.Equal((await NumberAsync(first), _customer), (Text(Items(held, "orders")[0], "number"), IdOrNull(Items(held, "orders")[0], "customerId")));
        Assert.Equal("60.00", await AdvancesAccountAsync());

        // The end of the asked day: money of yesterday is held then, and nothing that came today.
        await DatedAsync("order_advances", earlier, Yesterday);
        var before = await HeldAsync(_sales.Client, $"?date={Yesterday}");
        Assert.Equal((Yesterday, "30.00", 1), (Text(before, "date"), Text(before, "total"), Items(before, "orders").Count));
        Assert.Empty(Items(await HeldAsync(_sales.Client, $"?date={_sales.TodayPlus(-2)}"), "orders"));
        await RefusedAsync(_sales.Client.GetAsync("/api/payments/advances/held?date=2026-02-30", Ct), HttpStatusCode.BadRequest, "payments.date_invalid");

        // Whoever is limited to the second shop sees its order only.
        var member = await MemberAsync(host.Harness, _sales.Client, "Sales");
        await RestrictAsync(host.Harness, member.Email, second);
        var own = await HeldAsync(member.Browser);
        Assert.Equal(("9.00", other), (Text(own, "total"), IdOrNull(Assert.Single(Items(own, "orders")), "orderId")));
    }

    [Fact]
    public async Task No_more_cash_is_given_back_than_the_order_took_in_cash_unless_the_member_may_undo_payments()
    {
        var seller = (await MemberAsync(host.Harness, _sales.Client, "Sales")).Browser;
        var order = await OrderAsync();
        await _sales.TakenAsync(order, "50.00");
        await _sales.TakenAsync(order, "20.00", "cash");
        await _sales.TakenAsync(await OrderAsync(), "90.00", "cash");

        await RefusedAsync(AdvanceCalls.GiveBackAsync(seller, order, "20.01", "cash"), HttpStatusCode.Conflict, CashAboveTaken);
        await CreatedAsync(AdvanceCalls.GiveBackAsync(seller, order, "20.01", "card"));
        var givenBack = Id(await CreatedAsync(AdvanceCalls.GiveBackAsync(seller, order, "20.00", "cash")));
        await RefusedAsync(AdvanceCalls.GiveBackAsync(seller, order, "0.01", "cash"), HttpStatusCode.Conflict, CashAboveTaken);

        // Cash given back by mistake may be given back again, cash taken by mistake may not.
        await CreatedAsync(_sales.UndoAdvanceAsync(givenBack));
        await CreatedAsync(AdvanceCalls.GiveBackAsync(seller, order, "20.00", "cash"));
        await CreatedAsync(_sales.UndoAdvanceAsync(await _sales.TakenAsync(order, "5.00", "cash")));
        var refused = await AdvanceCalls.GiveBackAsync(seller, order, "5.00", "cash");
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal((HttpStatusCode.Conflict, CashAboveTaken), (refused.StatusCode, Text(problem, "code")));
        Assert.Equal("/amount", Assert.Single(problem.GetProperty("errors").EnumerateObject()).Name);
        // Nothing is left, and the seller may read payments: the sentence says so and the facts carry it.
        Assert.StartsWith("None of the cash taken on this order is left", Text(problem, "title"));
        Assert.Equal(("0.00", "AZN"), (Text(problem, "most"), Text(problem, "currency")));

        var accountant = (await MemberAsync(host.Harness, _sales.Client, "Accountant")).Browser;
        await CreatedAsync(AdvanceCalls.GiveBackAsync(accountant, order, "5.00", "cash"));
    }

    [Fact]
    public async Task Cash_an_invoice_gave_back_of_the_orders_money_is_not_given_back_again_on_the_order()
    {
        var seller = (await MemberAsync(host.Harness, _sales.Client, "Sales")).Browser;
        var order = await _sales.AdvanceOrderAsync(_customer, _shop, _product, "8", "25.00");
        await _sales.TakenAsync(order, "20.00", "cash");
        await _sales.TakenAsync(order, "5.00", "card");
        var (invoice, _) = await _sales.UsedAsync(order, "4");
        await PayAsync(invoice, "30.00", "cash");
        await PayAsync(invoice, "45.00", "card");
        await _sales.TakenAsync(order, "30.00", "card");

        var today = DateOnly.Parse(_sales.Today, CultureInfo.InvariantCulture);

        // Another order's invoice gives back cash too: it is not this order's.
        var other = await OrderAsync();
        await _sales.TakenAsync(other, "25.00", "card");
        var (otherInvoice, _) = await _sales.UsedAsync(other, "1");
        await ReturnedAsync(otherInvoice, "1", "25.00");

        // The invoice gives back 45.00 in cash: the 30.00 paid on it, and 15.00 of the 20.00 the order took. Its card money is no cash.
        var (refund, line) = await ReturnedAsync(invoice, "4", "45.00");
        await CreatedAsync(RefundAsync(_sales.Client, new PostedInvoice(invoice, line), "10.00", "card", today));
        await RefusedAsync(AdvanceCalls.GiveBackAsync(seller, order, "5.01", "cash"), HttpStatusCode.Conflict, CashAboveTaken);
        await CreatedAsync(AdvanceCalls.GiveBackAsync(seller, order, "5.00", "cash"));
        await RefusedAsync(AdvanceCalls.GiveBackAsync(seller, order, "0.01", "cash"), HttpStatusCode.Conflict, CashAboveTaken);

        // Undone on the invoice, its 15.00 are there for the order again.
        await CreatedAsync(UndoRefundAsync(_sales.Client, refund, today));
        await RefusedAsync(AdvanceCalls.GiveBackAsync(seller, order, "15.01", "cash"), HttpStatusCode.Conflict, CashAboveTaken);
        await CreatedAsync(AdvanceCalls.GiveBackAsync(seller, order, "15.00", "cash"));
    }

    private Task<JsonElement> PayAsync(Guid invoice, string amount, string method) => CreatedAsync(_sales.PostJsonAsync(
        "/api/payments/payments", new { invoiceId = invoice, amount, method, paymentDate = _sales.Today }));

    /// <summary>Returns the goods of an invoice and gives cash back on it, as a member who may undo payments.</summary>
    private async Task<(Guid Refund, Guid Line)> ReturnedAsync(Guid invoice, string quantity, string cash)
    {
        var line = Id(Items(await ReadAsync(_sales.Client, $"/api/sales/invoices/{invoice}"), "lines")[0]);
        var note = Id(await CreatedAsync(_sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = _sales.Today, lines = new[] { new { invoiceLineId = line, quantity } } })));
        await _sales.PostAndReadAsync(note);
        return (Id(await CreatedAsync(RefundAsync(_sales.Client, new PostedInvoice(invoice, line), cash, "cash"))), line);
    }

    private Task<Guid> OrderAsync() => _sales.AdvanceOrderAsync(_customer, _shop, _product, "4", "25.00");

    private async Task<Guid> SecondShopAsync()
    {
        var second = await _sales.CreateWarehouseAsync("SECOND");
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(second, _product, 100m, 10m));
        return second;
    }

    private async Task<string> NumberAsync(Guid order) => Text(await ReadAsync(_sales.Client, $"/api/sales/orders/{order}"), "number")!;

    /// <summary>Dates a row another day, past the trigger that keeps it unchanged: the routes write order money on today's date only.</summary>
    private async Task DatedAsync(string table, Guid row, string date)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var transaction = await owner.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(owner, "SET LOCAL session_replication_role = replica", Ct);
        Assert.Equal(1, await TestDatabase.ExecuteAsync(owner, $"UPDATE payments.{table} SET date = '{date}' WHERE id = '{row}'", Ct));
        await transaction.CommitAsync(Ct);
    }

    /// <summary>What the ledger's account of customer advances owes customers.</summary>
    private async Task<string> AdvancesAccountAsync()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return Assert.Single(await TestDatabase.StringsAsync(
            owner,
            $"""
             SELECT round(sum(l.credit - l.debit), 2)::text
               FROM ledger.journal_lines l JOIN ledger.journal_entries e ON e.id = l.entry_id
              WHERE e.tenant_id = '{_sales.Tenant.Value}' AND l.account_code = '543'
             """,
            Ct));
    }

    private Task<JsonElement> DayAsync(string date, Guid? till = null) =>
        ReadAsync(_sales.Client, $"/api/payments/day-totals?date={date}{(till is { } id ? $"&warehouseId={id}" : string.Empty)}");

    private static Task<JsonElement> HeldAsync(HttpClient browser, string query = "") => ReadAsync(browser, $"/api/payments/advances/held{query}");

    private async Task<List<JsonElement>> RowsAsync(string path) => [.. (await ReadAsync(_sales.Client, path)).EnumerateArray()];

    private async Task<string[]> FileAsync(string query)
    {
        var response = await _sales.Client.GetAsync($"/api/payments/payments/export?{query}", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync(Ct)).Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
    }

    private static async Task<JsonElement> ReadAsync(HttpClient browser, string path)
    {
        var response = await browser.GetAsync(path, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{path} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static void AssertUsed(JsonElement day, string total, params (Guid Order, string Amount)[] orders)
    {
        var used = day.GetProperty("paidFromAdvances");
        Assert.Equal(total, Text(used, "total"));
        Assert.Equal(orders, Items(used, "orders").Select(row => (IdOrNull(row, "orderId")!.Value, Text(row, "amount")!)));
    }

    private static void AssertFigures(JsonElement of, string method, string taken, string back, int undos, string undone, string result)
    {
        var figures = of.GetProperty(method);
        var undo = figures.GetProperty("undone");
        Assert.Equal(
            (taken, back, undos, undone, result),
            (Text(figures, "in")!, Text(figures, "back")!, undo.GetProperty("count").GetInt32(), Text(undo, "amount")!, Text(figures, "result")!));
    }

    private static List<JsonElement> Items(JsonElement of, string list) => [.. of.GetProperty(list).EnumerateArray()];

    private static Guid Id(JsonElement row) => row.GetProperty("id").GetGuid();

    private static Guid? IdOrNull(JsonElement row, string name) =>
        row.GetProperty(name) is { ValueKind: JsonValueKind.String } value ? value.GetGuid() : null;

    private static string? Text(JsonElement row, string name) => row.TryGetProperty(name, out var value) ? value.GetString() : null;
}
