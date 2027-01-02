using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Sales.Contracts;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>An invoice paid from an old advance of its customer, and such a use taken back (ERPCO-1076, stage S2).</summary>
public sealed class OpeningAdvanceUseTests(PostgresFixture postgres, RefundHost host)
    : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private const string Advances = "/api/payments/opening-advances";

    private const string AboveLeft = "payments.opening_advance_exceeds_left";

    private const string AboveOwed = "payments.opening_advance_exceeds_invoice";

    private const string InUse = "payments.opening_advance_in_use";

    /// <summary>The day in Baku: the host's clock stands at 20:30 UTC, which is past midnight there.</summary>
    private static readonly DateOnly Today = RefundHost.Today.AddDays(1);

    private static readonly DateOnly Start = Today.AddDays(-9);

    private static readonly DateOnly Sold = Today.AddDays(-5);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await host.EnsureStartedAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Two_old_advances_pay_one_invoice_and_every_reader_agrees_without_money_moving()
    {
        await using var company = await CompanyAsync("use-books");
        var customer = await company.CreateCustomerAsync();
        var first = await AdvanceAsync(company, customer, "60.00", "AV-1");
        var second = await AdvanceAsync(company, customer, "70.00", "AV-2");
        var invoice = await InvoiceAsync(company, customer);
        var tills = await TillsAsync(company);

        await UsedAsync(company, first, invoice, "60.00");
        var use = await UsedAsync(company, second, invoice, "40.00");

        Assert.Equal([$"543 40.00 {Text(Today)}", $"211 -40.00 {Text(Today)}"], await BookedAsync(company, "payments.advance_application", Id(use)));
        Assert.Equal(
            (second, invoice, Text(Today), "40.00", JsonValueKind.Null),
            (use.GetProperty("openingAdvanceId").GetGuid(), use.GetProperty("invoiceId").GetGuid(), Field(use, "date"), Field(use, "amount"),
                use.GetProperty("orderId").ValueKind));
        await AssertOwedAsync(company, invoice, "100.00", "0.00");

        var rows = await RowsAsync(company);
        Assert.Equal([("AV-1", "60.00", "0.00"), ("AV-2", "70.00", "30.00")], rows.Select(row => (Field(row, "number"), Field(row, "amount"), Field(row, "left"))));
        var kept = Assert.Single(rows[1].GetProperty("uses").EnumerateArray());
        Assert.Equal((Id(use), invoice, "40.00", Text(Today)), (Id(kept), kept.GetProperty("invoiceId").GetGuid(), Field(kept, "amount"), Field(kept, "date")));
        Assert.Equal(await NumberAsync(company, invoice), Field(kept, "invoiceNumber"));

        // What is held: an advance used up is gone from the day of its use, and stands on every day before.
        Assert.Equal([(second, "30.00")], await HeldAsync(company, Today));
        Assert.Equal([(first, "60.00"), (second, "70.00")], await HeldAsync(company, Today.AddDays(-1)));

        // The day shows the uses beside the takings, and no till, method or total has them.
        var day = await ReadAsync(company, $"/api/payments/day-totals?date={Text(Today)}");
        var used = day.GetProperty("paidFromAdvances");
        Assert.Equal(("100.00", 0), (Field(used, "total"), used.GetProperty("orders").GetArrayLength()));
        Assert.Equal(
            [(first, "AV-1", customer, "60.00"), (second, "AV-2", customer, "40.00")],
            used.GetProperty("openingAdvances").EnumerateArray().Select(row =>
                (Id(row), Field(row, "number")!, row.GetProperty("customerId").GetGuid(), Field(row, "amount")!)));
        Assert.Equal(0, day.GetProperty("rows").GetArrayLength());
        Assert.Equal(tills, await TillsAsync(company));

        await AssertMonthAsync(company, "30.00");
        await AssertCustomerAsync(company, customer, total: "0.00", oldAdvance: "30.00");
    }

    [Fact]
    public async Task A_use_is_taken_back_once_and_the_advance_can_be_used_again_or_undone()
    {
        await using var company = await CompanyAsync("use-back");
        var customer = await company.CreateCustomerAsync();
        var advance = await AdvanceAsync(company, customer, "80.00", "AV-1");
        var invoice = await InvoiceAsync(company, customer);
        var use = Id(await UsedAsync(company, advance, invoice, "50.00"));

        // While an invoice uses it the advance stays, and the refusal says which invoice.
        using (var refused = await ReverseAsync(company.Client, advance))
        {
            var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal((HttpStatusCode.Conflict, InUse, "AV-1"), (refused.StatusCode, Field(problem, "code"), Field(problem, "advance")));
            Assert.Equal([await NumberAsync(company, invoice)], problem.GetProperty("invoices").EnumerateArray().Select(number => number.GetString()));
        }

        await RefusedAsync(company.TakeBackAsync(use, null), HttpStatusCode.BadRequest, "payments.reason_invalid");
        JsonElement back = default;
        await company.TrackedAsync(async () => back = await CreatedAsync(company.TakeBackAsync(use)));

        Assert.Equal(("-50.00", use, advance), (Field(back, "amount"), back.GetProperty("reversesId").GetGuid(), back.GetProperty("openingAdvanceId").GetGuid()));
        Assert.Equal([$"211 50.00 {Text(Today)}", $"543 -50.00 {Text(Today)}"], await BookedAsync(company, "payments.advance_unapply", Id(back)));
        await AssertOwedAsync(company, invoice, "0.00", "100.00");
        var row = Assert.Single(await RowsAsync(company));
        Assert.Equal(("80.00", 0), (Field(row, "left"), row.GetProperty("uses").GetArrayLength()));
        Assert.Empty((await ReadAsync(company, $"/api/payments/day-totals?date={Text(Today)}")).GetProperty("paidFromAdvances").GetProperty("openingAdvances").EnumerateArray());
        await AssertMonthAsync(company, "80.00");
        await AssertCustomerAsync(company, customer, total: "100.00", oldAdvance: "80.00");

        await RefusedAsync(company.TakeBackAsync(use), HttpStatusCode.Conflict, "payments.already_reversed");
        await RefusedAsync(company.TakeBackAsync(Id(back)), HttpStatusCode.UnprocessableEntity, "payments.not_reversible");

        // Unlike an order's money, an old advance is used on the same invoice again.
        var again = Id(await UsedAsync(company, advance, invoice, "80.00"));
        await company.TrackedAsync(() => CreatedAsync(company.TakeBackAsync(again)));

        // A customer switched off since: the use is theirs and the undo is still allowed.
        await OwnerAsync($"UPDATE parties.parties SET is_active = false WHERE id = '{customer}'");
        await company.TrackedAsync(() => CreatedAsync(ReverseAsync(company.Client, advance)));
        Assert.Empty(await RowsAsync(company));
        await RefusedAsync(UseAsync(company.Client, advance, invoice, "1.00"), HttpStatusCode.Conflict, "payments.already_reversed");
        await AssertMonthAsync(company, "0.00");
    }

    [Fact]
    public async Task A_use_is_refused_with_what_is_wrong_and_writes_nothing()
    {
        await using var company = await CompanyAsync("use-refused");
        var customer = await company.CreateCustomerAsync();
        var stranger = await company.CreateCustomerAsync("Other MMC", "2222222222");
        var advance = await AdvanceAsync(company, customer, "150.00", "AV-1");
        var invoice = await InvoiceAsync(company, customer);
        var others = await InvoiceAsync(company, stranger);
        var draft = await company.DraftAsync(customer, _shop, _service, 1m, 25.00m, Text(Sold));

        await RefusedAsync(UseAsync(company.Client, advance, invoice, "0.00"), HttpStatusCode.BadRequest, "payments.amount_invalid");
        await RefusedAsync(UseAsync(company.Client, advance, invoice, "1,250"), HttpStatusCode.BadRequest, "payments.amount_mark");
        await RefusedAsync(UseAsync(company.Client, Guid.CreateVersion7(), invoice, "1.00"), HttpStatusCode.NotFound, "payments.opening_advance_not_found");
        await RefusedAsync(UseAsync(company.Client, advance, Guid.CreateVersion7(), "1.00"), HttpStatusCode.NotFound, "payments.invoice_not_found");
        await RefusedAsync(UseAsync(company.Client, advance, draft, "1.00"), HttpStatusCode.NotFound, "payments.invoice_not_found");

        using (var refused = await UseAsync(company.Client, advance, others, "1.00"))
        {
            var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal(
                (HttpStatusCode.Conflict, "payments.opening_advance_other_customer", "AV-1", "Other MMC"),
                (refused.StatusCode, Field(problem, "code"), Field(problem, "advance"), Field(problem, "invoiceCustomer")));
        }

        await AssertTooMuchAsync(company, advance, invoice, "100.01", AboveOwed, faults: 1);
        await AssertTooMuchAsync(company, advance, invoice, "150.01", AboveLeft, faults: 2);
        await UsedAsync(company, advance, invoice, "90.00");
        await AssertTooMuchAsync(company, advance, invoice, "10.01", AboveOwed, faults: 1);
        var next = await InvoiceAsync(company, customer);
        await AssertTooMuchAsync(company, advance, next, "60.01", AboveLeft, faults: 1);

        // The row that took an advance back holds no money.
        var wrong = await AdvanceAsync(company, customer, "5.00", "AV-9");
        JsonElement undo = default;
        await company.TrackedAsync(async () => undo = await CreatedAsync(ReverseAsync(company.Client, wrong)));
        await RefusedAsync(UseAsync(company.Client, Id(undo), invoice, "1.00"), HttpStatusCode.UnprocessableEntity, "payments.opening_advance_is_undo");

        Assert.Equal(1, await UsesAsync(company));
    }

    [Fact]
    public async Task An_advance_that_is_not_in_the_books_yet_is_not_used()
    {
        await using var company = await CompanyAsync("use-unbooked");
        var customer = await company.CreateCustomerAsync();
        var invoice = await InvoiceAsync(company, customer);
        var advance = Guid.CreateVersion7();
        await OwnerAsync($"""
            INSERT INTO payments.customer_opening_advances
              (id, tenant_id, customer_id, old_number, document_date, amount, currency, entry_date, created_at, created_by)
            VALUES ('{advance}', '{company.Tenant.Value}', '{customer}', 'N', '{Text(Start.AddDays(-30))}', 5.00, 'AZN', '{Text(Start)}', now(), gen_random_uuid())
            """);

        await RefusedAsync(UseAsync(company.Client, advance, invoice, "1.00"), HttpStatusCode.Conflict, "payments.original_not_booked");
    }

    [Fact]
    public async Task A_use_that_a_refund_rests_on_is_not_taken_back()
    {
        await using var company = await CompanyAsync("use-refund");
        var customer = await company.CreateCustomerAsync();
        var advance = await AdvanceAsync(company, customer, "100.00", "AV-1");
        var invoice = await InvoiceAsync(company, customer);
        var use = Id(await UsedAsync(company, advance, invoice, "100.00"));
        var line = Id((await ReadAsync(company, $"/api/sales/invoices/{invoice}")).GetProperty("lines")[0]);
        var note = Id(await CreatedAsync(company.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = Text(Today), kind = "price", lines = new[] { new { invoiceLineId = line, newUnitPrice = "5.00" } } })));
        await company.TrackedAsync(() => company.PostAndReadAsync(note));
        var posted = new PostedInvoice(invoice, line);

        // Nobody knows how the customer paid in the old program, so a member who may not undo payments gives none of it back in cash.
        var seller = await LocationScopeSetup.MemberAsync(host.Harness, company.Client, "Sales");
        await RefusedAsync(RefundAsync(seller.Browser, posted, "80.00", "cash", till: _shop), HttpStatusCode.Conflict, "payments.cash_above_taken");

        var refund = Guid.Empty;
        await company.TrackedAsync(async () => refund = Id(await CreatedAsync(RefundAsync(company.Client, posted, "80.00", "bank", Today))));
        await RefusedAsync(company.TakeBackAsync(use), HttpStatusCode.Conflict, "payments.undo_refund_first");

        await company.TrackedAsync(() => CreatedAsync(UndoRefundAsync(company.Client, refund, Today)));
        await company.TrackedAsync(() => CreatedAsync(company.TakeBackAsync(use)));
        Assert.Equal("100.00", Field(Assert.Single(await RowsAsync(company)), "left"));
    }

    /// <summary>An invoice made from an order is paid by an old advance, and the order shows it without the money becoming the order's.</summary>
    [Fact]
    public async Task An_old_advance_beside_the_money_of_an_order_stays_apart_from_it()
    {
        await using var company = await CompanyAsync("use-order");
        var customer = await company.CreateCustomerAsync();
        var advance = await AdvanceAsync(company, customer, "80.00", "AV-1");
        var order = await company.AdvanceOrderAsync(customer, _shop, _service, quantity: "4", unitPrice: "25.00");
        await company.TrackedAsync(() => company.TakenAsync(order, "30.00"));
        var (invoice, application) = await company.UsedAsync(order, "4", Text(Today));
        Assert.Equal("part", await PaidStateAsync(company, order));

        var use = Id(await UsedAsync(company, advance, invoice, "70.00"));

        await AssertOwedAsync(company, invoice, "100.00", "0.00");
        Assert.Equal("full", await PaidStateAsync(company, order));
        var money = await company.AdvancesAsync(order);
        Assert.Equal(("0.00", application), (Field(money, "held"), Id(Assert.Single(money.GetProperty("applications").EnumerateArray()))));
        var used = (await ReadAsync(company, $"/api/payments/day-totals?date={Text(Today)}")).GetProperty("paidFromAdvances");
        Assert.Equal(("100.00", "30.00", "70.00"), (
            Field(used, "total"),
            Field(Assert.Single(used.GetProperty("orders").EnumerateArray()), "amount"),
            Field(Assert.Single(used.GetProperty("openingAdvances").EnumerateArray()), "amount")));
        await AssertMonthAsync(company, "10.00");

        // Each goes back to where it came from.
        await company.TrackedAsync(() => CreatedAsync(company.TakeBackAsync(application)));
        Assert.Equal("10.00", Field(Assert.Single(await RowsAsync(company)), "left"));
        await company.TrackedAsync(() => CreatedAsync(company.TakeBackAsync(use)));
        Assert.Equal("30.00", Field(await company.AdvancesAsync(order), "held"));
        Assert.Equal("80.00", Field(Assert.Single(await RowsAsync(company)), "left"));
        await AssertMonthAsync(company, "110.00");
    }

    [Fact]
    public async Task At_once_an_advance_is_never_used_above_what_it_holds_nor_undone_under_a_use()
    {
        await using var company = await CompanyAsync("use-race");
        var customer = await company.CreateCustomerAsync();
        var (one, two) = (await InvoiceAsync(company, customer), await InvoiceAsync(company, customer));
        var key = $"opening_advance:{company.Tenant.Value}:{customer}";
        var advance = await AdvanceAsync(company, customer, "80.00", "AV-1");

        await CustomerOpeningDebtTests.AssertOneOfTwoAsync(
            await CustomerOpeningDebtTests.QueuedAsync(
                company, key, () => UseAsync(company.Client, advance, one, "50.00"), () => UseAsync(company.Client, advance, two, "50.00")),
            AboveLeft);
        Assert.Equal("30.00", Field(Assert.Single(await RowsAsync(company)), "left"));

        // A use first, then the undo of its advance: whichever goes first, the other is refused.
        var other = await AdvanceAsync(company, customer, "10.00", "AV-2");
        await CustomerOpeningDebtTests.AssertOneOfTwoAsync(
            await CustomerOpeningDebtTests.QueuedAsync(
                company, key, () => UseAsync(company.Client, other, two, "10.00"), () => ReverseAsync(company.Client, other)),
            InUse);
        var third = await AdvanceAsync(company, customer, "10.00", "AV-3");
        await CustomerOpeningDebtTests.AssertOneOfTwoAsync(
            await CustomerOpeningDebtTests.QueuedAsync(
                company, key, () => ReverseAsync(company.Client, third), () => UseAsync(company.Client, third, two, "10.00")),
            "payments.already_reversed");
    }

    /// <summary>A payment takes the invoice's lock and not the customer's, so only that lock keeps the two from paying the invoice twice.</summary>
    [Fact]
    public async Task A_use_and_its_undo_wait_for_the_invoice()
    {
        await using var company = await CompanyAsync("use-invoice-lock");
        var customer = await company.CreateCustomerAsync();
        var advance = await AdvanceAsync(company, customer, "100.00", "AV-1");
        var invoice = await InvoiceAsync(company, customer);

        await CustomerOpeningDebtTests.AssertOneOfTwoAsync(
            await CustomerOpeningDebtTests.QueuedAsync(
                company, ReceivableLock.Key(invoice), () => PayAsync(company, invoice, "60.00"), () => UseAsync(company.Client, advance, invoice, "60.00")),
            AboveOwed);

        // The undo goes first and leaves 40.00 owed again, so the payment behind it is taken.
        var use = Id(await UsedAsync(company, advance, invoice, "40.00"));
        var answers = await CustomerOpeningDebtTests.QueuedAsync(
            company, ReceivableLock.Key(invoice), () => company.TakeBackAsync(use), () => PayAsync(company, invoice, "40.00"));
        Assert.All(answers, answer => Assert.Equal(HttpStatusCode.Created, answer.StatusCode));
    }

    /// <summary>The day of a use is never before another row of its advance, or a day in between would hold less than nothing.</summary>
    [Fact]
    public async Task A_use_is_dated_no_earlier_than_its_invoice_and_its_undo_no_earlier_than_the_use()
    {
        await using var company = await CompanyAsync("use-dates");
        var customer = await company.CreateCustomerAsync();
        var advance = await AdvanceAsync(company, customer, "100.00", "AV-1");
        var invoice = await InvoiceAsync(company, customer);
        var use = Id(await UsedAsync(company, advance, invoice, "40.00"));
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"""
                 SET session_replication_role = replica;
                 UPDATE payments.advance_applications SET date = '{Text(Today.AddDays(2))}' WHERE id = '{use}';
                 SET session_replication_role = DEFAULT;
                 """,
                Ct);
        }

        Assert.Equal(Text(Today.AddDays(2)), Field(await UsedAsync(company, advance, invoice, "10.00"), "date"));
        Assert.Equal(Text(Today.AddDays(2)), Field(await CreatedAsync(company.TakeBackAsync(use)), "date"));
    }

    [Fact]
    public async Task A_member_without_the_right_or_limited_to_a_shop_uses_nothing_and_another_company_sees_nothing()
    {
        await using var company = await CompanyAsync("use-rights");
        var customer = await company.CreateCustomerAsync();
        var advance = await AdvanceAsync(company, customer, "50.00", "AV-1");
        var invoice = await InvoiceAsync(company, customer);
        var use = Id(await UsedAsync(company, advance, invoice, "10.00"));

        var seller = await LocationScopeSetup.MemberAsync(host.Harness, company.Client, "Sales");
        Assert.Equal(HttpStatusCode.Forbidden, (await UseAsync(seller.Browser, advance, invoice, "1.00")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await AdvanceCalls.TakeBackAsync(seller.Browser, use)).StatusCode);

        // The right alone is not enough: an old advance belongs to no shop, not even one the member works in.
        var limited = await LocationScopeSetup.MemberAsync(host.Harness, company.Client, "Accountant");
        Assert.Equal("40.00", Field(await limited.Browser.GetFromJsonAsync<JsonElement>($"/api/payments/customers/{customer}/debt", Ct), "oldAdvance"));
        await LocationScopeSetup.RestrictAsync(host.Harness, limited.Email, _shop);
        await RefusedAsync(UseAsync(limited.Browser, advance, invoice, "1.00"), HttpStatusCode.Forbidden, "access.out_of_scope");
        await RefusedAsync(AdvanceCalls.TakeBackAsync(limited.Browser, use), HttpStatusCode.NotFound, "payments.advance_not_found");
        var debt = await limited.Browser.GetFromJsonAsync<JsonElement>($"/api/payments/customers/{customer}/debt", Ct);
        Assert.Equal(("90.00", JsonValueKind.Null), (Field(debt, "total"), debt.GetProperty("oldAdvance").ValueKind));
        Assert.Equal(HttpStatusCode.Forbidden, (await limited.Browser.GetAsync($"/api/reporting/receivables?asOf={Text(Today)}", Ct)).StatusCode);
        var day = await limited.Browser.GetFromJsonAsync<JsonElement>($"/api/payments/day-totals?date={Text(Today)}&warehouseId={_shop}", Ct);
        Assert.Equal(
            ("0.00", 0),
            (Field(day.GetProperty("paidFromAdvances"), "total"), day.GetProperty("paidFromAdvances").GetProperty("openingAdvances").GetArrayLength()));

        await using var other = await CompanyAsync("use-other");
        await RefusedAsync(UseAsync(other.Client, advance, invoice, "1.00"), HttpStatusCode.NotFound, "payments.opening_advance_not_found");
        await RefusedAsync(other.TakeBackAsync(use), HttpStatusCode.NotFound, "payments.advance_not_found");
        Assert.Equal(1, await UsesAsync(company));
    }

    private Guid _shop;

    private Guid _service;

    internal static Guid Id(JsonElement row) => row.GetProperty("id").GetGuid();

    internal static string? Field(JsonElement row, string name) => row.GetProperty(name).GetString();

    internal static Dictionary<string, string> Key() => new() { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") };

    internal static Task<HttpResponseMessage> UseAsync(HttpClient browser, Guid advance, Guid invoice, string amount) =>
        BffHarness.PostJsonAsync(browser, $"{Advances}/{advance}/uses", new { invoiceId = invoice, amount }, Key());

    internal static Task<HttpResponseMessage> ReverseAsync(HttpClient browser, Guid advance) =>
        BffHarness.PostJsonAsync(browser, $"{Advances}/{advance}/reverse", new { reason = "Typed wrong" }, Key());

    private static Task<HttpResponseMessage> PayAsync(SalesHarness company, Guid invoice, string amount) =>
        company.PostJsonAsync("/api/payments/payments", new { invoiceId = invoice, amount, method = "bank", paymentDate = Text(Today) });

    /// <summary>The use, once the ledger has handled it.</summary>
    internal static async Task<JsonElement> UsedAsync(SalesHarness company, Guid advance, Guid invoice, string amount)
    {
        JsonElement use = default;
        await company.TrackedAsync(async () => use = await CreatedAsync(UseAsync(company.Client, advance, invoice, amount)));
        return use;
    }

    internal static async Task<Guid> AdvanceAsync(SalesHarness company, Guid customer, string amount, string number)
    {
        JsonElement saved = default;
        await company.TrackedAsync(async () => saved = await CreatedAsync(BffHarness.PostJsonAsync(
            company.Client,
            Advances,
            new { lines = new[] { new { customerId = customer, amount, number, documentDate = Text(Start.AddDays(-30)) } } },
            Key())));
        return Id(saved.GetProperty("rows")[0]);
    }

    /// <summary>A posted invoice of 100.00.</summary>
    private async Task<Guid> InvoiceAsync(SalesHarness company, Guid customer)
    {
        var draft = await company.DraftAsync(customer, _shop, _service, 4m, 25.00m, Text(Sold));
        await company.TrackedAsync(async () => Assert.Equal("100.00", Field(await company.PostAndReadAsync(draft), "gross")));
        return draft;
    }

    internal static async Task<string?> NumberAsync(SalesHarness company, Guid invoice) =>
        Field(await ReadAsync(company, $"/api/sales/invoices/{invoice}"), "number");

    private static async Task<string?> PaidStateAsync(SalesHarness company, Guid order) =>
        Field((await ReadAsync(company, $"/api/sales/orders/{order}")).GetProperty("paid"), "state");

    internal static async Task<JsonElement> ReadAsync(SalesHarness company, string path)
    {
        using var response = await company.Client.GetAsync(path, Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    internal static async Task<List<JsonElement>> RowsAsync(SalesHarness company) =>
        [.. (await ReadAsync(company, Advances)).GetProperty("rows").EnumerateArray()];

    internal static async Task<List<(Guid, string?)>> HeldAsync(SalesHarness company, DateOnly day) =>
    [
        .. (await ReadAsync(company, $"/api/payments/advances/held?date={Text(day)}")).GetProperty("openingAdvances").EnumerateArray()
            .Select(row => (Id(row), Field(row, "amount"))),
    ];

    private static async Task<string> TillsAsync(SalesHarness company) =>
        (await ReadAsync(company, "/api/payments/tills")).GetRawText();

    private static async Task AssertOwedAsync(SalesHarness company, Guid invoice, string paid, string outstanding)
    {
        var owed = await ReadAsync(company, $"/api/payments/receivables/{invoice}");
        Assert.Equal((paid, outstanding), (Field(owed, "paid"), Field(owed, "outstanding")));
    }

    /// <summary>The refusal names the advance and the invoice, holds every fault and says no sum.</summary>
    private static async Task AssertTooMuchAsync(SalesHarness company, Guid advance, Guid invoice, string amount, string code, int faults)
    {
        using var refused = await UseAsync(company.Client, advance, invoice, amount);
        var text = await refused.Content.ReadAsStringAsync(Ct);
        var problem = BffHarness.Json(text);
        Assert.Equal((HttpStatusCode.Conflict, code), (refused.StatusCode, Field(problem, "code")));
        Assert.Equal(("AV-1", await NumberAsync(company, invoice)), (Field(problem, "advance"), Field(problem, "invoice")));
        Assert.Equal(faults, problem.GetProperty("errors").GetProperty("/amount").GetArrayLength());
        Assert.DoesNotMatch(@"\d\.\d\d", Field(problem, "title")!);
    }

    /// <summary>The documents and the journal agree on tills, bank and money held, and on what customers owe.</summary>
    internal static async Task AssertMonthAsync(SalesHarness company, string held)
    {
        var month = await ReadAsync(company, $"/api/payments/month-end?month={Text(Today)[..7]}");
        Assert.All(month.GetProperty("checks").EnumerateArray(), check => Assert.True(check.GetProperty("matches").GetBoolean(), check.GetRawText()));
        Assert.Equal(held, Field(Assert.Single(month.GetProperty("checks").EnumerateArray(), check => Field(check, "key") == "orderMoney"), "documents"));
    }

    /// <summary>The customer's page and the receivables report: the advance stands beside the debt and is taken off neither.</summary>
    internal static async Task AssertCustomerAsync(SalesHarness company, Guid customer, string total, string oldAdvance)
    {
        var debt = await ReadAsync(company, $"/api/payments/customers/{customer}/debt");
        Assert.Equal((total, oldAdvance), (Field(debt, "total"), Field(debt, "oldAdvance")));

        var report = await ReadAsync(company, $"/api/reporting/receivables?asOf={Text(Today)}");
        Assert.Equal(total, Field(report.GetProperty("totals"), "total"));
        Assert.True(report.GetProperty("reconciliation").GetProperty("matches").GetBoolean(), report.GetRawText());
        var advances = report.GetProperty("oldAdvances");
        Assert.Equal(oldAdvance, Field(advances, "total"));
        var row = Assert.Single(advances.GetProperty("rows").EnumerateArray());
        Assert.Equal((customer, oldAdvance), (row.GetProperty("customerId").GetGuid(), Field(row, "amount")));
    }

    private static async Task RefusedAsync(Task<HttpResponseMessage> request, HttpStatusCode status, string code)
    {
        using var response = await request;
        Assert.Equal((status, code), (response.StatusCode, await SalesHarness.CodeOf(response)));
    }

    /// <summary>A company in Azerbaijan that pays no VAT and started nine days ago, with a shop and a service of its own.</summary>
    private async Task<SalesHarness> CompanyAsync(string prefix)
    {
        var company = SalesHarness.OnHost(host.Harness, prefix, "AZ", "AZN", taxId: "1400057421");
        await company.InitializeAsync();
        await company.StopVatAsync(Text(Start.AddDays(-400)));
        await company.StartedAsync(Start);
        (_shop, _service) = (await company.CreateWarehouseAsync(), await company.CreateProductAsync("S-1", kind: "service", vatRate: "18"));
        return company;
    }

    private async Task<long> UsesAsync(SalesHarness company)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.CountAsync(
            owner, $"SELECT count(*) FROM payments.advance_applications WHERE tenant_id = '{company.Tenant.Value}'", Ct);
    }

    private async Task OwnerAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(1, await TestDatabase.ExecuteAsync(owner, sql, Ct));
    }

    /// <summary>What a source posted: account, debit less credit and date of each line, debit first.</summary>
    private async Task<List<string>> BookedAsync(SalesHarness company, string sourceType, Guid source)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.StringsAsync(
            owner,
            string.Create(CultureInfo.InvariantCulture, $"""
             SELECT l.account_code || ' ' || (l.debit - l.credit)::text || ' ' || e.date::text
               FROM ledger.journal_lines l JOIN ledger.journal_entries e ON e.id = l.entry_id
              WHERE e.tenant_id = '{company.Tenant.Value}' AND e.source_type = '{sourceType}' AND e.source_event_id = '{source}'
              ORDER BY l.debit DESC
             """),
            Ct);
    }
}
