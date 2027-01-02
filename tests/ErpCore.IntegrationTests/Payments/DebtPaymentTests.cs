using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Authorization;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Reporting;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Sales.Contracts;
using Microsoft.Extensions.DependencyInjection;
using static ErpCore.IntegrationTests.Payments.CustomerOpeningDebtTests;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>Money a customer pays on what they owed at the start: recorded, booked, undone and listed (ERPCO-683, old debts 4b).</summary>
public sealed class DebtPaymentTests(PostgresFixture postgres, RefundHost host) : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private const string Payments = "/api/payments/payments";

    private const string Name = "Acme Sp. z o.o.";

    private static readonly DateOnly Start = Today.AddDays(-9);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await host.EnsureStartedAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task A_debt_is_paid_in_parts_and_only_cash_moves_the_till()
    {
        await using var company = await CompanyAsync("pay-parts");
        var shop = await company.CreateWarehouseAsync();
        var customer = await company.CreateCustomerAsync();
        var debt = await DebtAsync(company, customer, "INV-17", "100.00");

        var cash = await PaidAsync(company, debt, "30.00", "cash");
        var bank = await PaidAsync(company, debt, "20.00", "bank", Today);

        Assert.Equal(
            (null, debt, "INV-17", customer, Name, shop, "payment"),
            (Field(cash, "invoiceId"), cash.GetProperty("openingDebtId").GetGuid(), Field(cash, "oldNumber"),
                cash.GetProperty("customerId").GetGuid(), Field(cash, "customerName"), cash.GetProperty("warehouseId").GetGuid(), Field(cash, "kind")));
        Assert.Equal(JsonValueKind.Null, bank.GetProperty("warehouseId").ValueKind);
        Assert.Equal([$"221 30.00 {Text(Start)}", $"211 -30.00 {Text(Start)}"], await BookedAsync(company, "payments.payment", cash));
        Assert.Equal([$"223 20.00 {Text(Today)}", $"211 -20.00 {Text(Today)}"], await BookedAsync(company, "payments.payment", bank));
        await AssertDebtAsync(company, "50.00", "50.00");
        await AssertOwedAsync(company, Start, "70.00");
        await AssertOwedAsync(company, Today, "50.00");
        await AssertRowAsync(company, Start, customer, "70.00");
        await AssertRowAsync(company, Today, customer, "50.00");
        Assert.Equal("30.00", await TillAsync(company, shop));

        await RefusedAsync(PayAsync(company.Client, debt, "50.01"), HttpStatusCode.Conflict, "payments.exceeds_outstanding");
        await PaidAsync(company, debt, "50.00", "cash", Today);

        await AssertDebtAsync(company, "100.00", "0.00");
        await AssertOwedAsync(company, Today, "0.00");
        Assert.Empty((await ReadAsync(company, $"/api/reporting/receivables?asOf={Text(Today)}")).GetProperty("rows").EnumerateArray());
        Assert.Equal("80.00", await TillAsync(company, shop));
        Assert.Equal(3, (await RowsAsync(company, $"?openingDebtId={debt}")).Count);
        await RefusedAsync(PayAsync(company.Client, debt, "0.01"), HttpStatusCode.Conflict, "payments.exceeds_outstanding");
    }

    [Fact]
    public async Task Of_two_payments_at_once_only_what_is_left_is_taken()
    {
        await using var company = await CompanyAsync("pay-race");
        var debt = await DebtAsync(company, await company.CreateCustomerAsync(), "N", "100.00");

        var answers = await QueuedAsync(
            company,
            ReceivableLock.Key(debt),
            () => PayAsync(company.Client, debt, "60.00"),
            () => PayAsync(company.Client, debt, "60.00"));

        await AssertOneOfTwoAsync(answers, "payments.exceeds_outstanding");
        Assert.Single(await RowsAsync(company));
    }

    [Theory]
    [InlineData(true, "payments.opening_debt_has_payments")]
    [InlineData(false, "payments.opening_debt_reversed")]
    public async Task Of_a_payment_and_a_reversal_of_the_debt_at_once_one_is_taken(bool paymentFirst, string refusal)
    {
        await using var company = await CompanyAsync("pay-undo-race");
        var debt = await DebtAsync(company, await company.CreateCustomerAsync(), "N", "100.00");
        Func<Task<HttpResponseMessage>> pay = () => PayAsync(company.Client, debt, "60.00");
        Func<Task<HttpResponseMessage>> reverse = () => ReverseAsync(company.Client, debt);

        var answers = await QueuedAsync(company, ReceivableLock.Key(debt), paymentFirst ? [pay, reverse] : [reverse, pay]);

        Assert.Equal(HttpStatusCode.Created, answers[0].StatusCode);
        Assert.Equal((HttpStatusCode.Conflict, refusal), (answers[1].StatusCode, await SalesHarness.CodeOf(answers[1])));
    }

    [Fact]
    public async Task A_debt_with_money_on_it_is_reversed_only_after_the_payment_is_undone()
    {
        await using var company = await CompanyAsync("pay-undo");
        var shop = await company.CreateWarehouseAsync();
        var customer = await company.CreateCustomerAsync();
        var debt = await DebtAsync(company, customer, "INV-17", "100.00");
        var payment = (await PaidAsync(company, debt, "30.00", "cash")).GetProperty("id").GetGuid();

        await RefusedAsync(ReverseAsync(company.Client, debt), HttpStatusCode.Conflict, "payments.opening_debt_has_payments");

        JsonElement undo = default;
        await company.TrackedAsync(async () => undo = await CreatedAsync(UndoAsync(company.Client, payment, Today)));
        Assert.Equal(
            ("payment_undo", null, debt, "INV-17", Name, payment),
            (Field(undo, "kind"), Field(undo, "invoiceId"), undo.GetProperty("openingDebtId").GetGuid(), Field(undo, "oldNumber"),
                Field(undo, "customerName"), undo.GetProperty("reversesId").GetGuid()));
        Assert.Equal([$"211 30.00 {Text(Today)}", $"221 -30.00 {Text(Today)}"], await BookedAsync(company, "payments.payment_reversal", undo));
        Assert.Equal("0.00", await TillAsync(company, shop));
        await AssertDebtAsync(company, "0.00", "100.00");
        await RefusedAsync(UndoAsync(company.Client, payment, Today), HttpStatusCode.Conflict, "payments.already_reversed");

        await company.TrackedAsync(() => CreatedAsync(ReverseAsync(company.Client, debt)));

        // Between the payment and its undo the customer had paid money for a debt that was never there.
        await AssertOwedAsync(company, Start, "-30.00");
        await AssertRowAsync(company, Start, customer, "-30.00", "-30.00");
        await AssertOwedAsync(company, Today, "0.00");
        await RefusedAsync(PayAsync(company.Client, debt, "1.00"), HttpStatusCode.Conflict, "payments.opening_debt_reversed");
    }

    [Fact]
    public async Task A_payment_names_one_target_and_an_old_debt_of_this_company()
    {
        await using var company = await CompanyAsync("pay-target");
        var debt = await DebtAsync(company, await company.CreateCustomerAsync(), "N", "100.00");
        var reversed = await DebtAsync(company, await company.CreateCustomerAsync("Other", "3333333333"), "N", "1.00");
        JsonElement counter = default;
        await company.TrackedAsync(async () => counter = await CreatedAsync(ReverseAsync(company.Client, reversed)));

        foreach (var target in new[] { new { invoiceId = (Guid?)Guid.CreateVersion7(), openingDebtId = (Guid?)debt }, new { invoiceId = (Guid?)null, openingDebtId = (Guid?)null } })
        {
            await RefusedAsync(
                company.PostJsonAsync(Payments, new { target.invoiceId, target.openingDebtId, amount = "1.00", method = "bank", paymentDate = Text(Start) }),
                HttpStatusCode.BadRequest,
                "payments.target_invalid");
        }

        await RefusedAsync(PayAsync(company.Client, Guid.CreateVersion7(), "1.00"), HttpStatusCode.NotFound, "payments.opening_debt_not_found");
        await RefusedAsync(
            PayAsync(company.Client, counter.GetProperty("id").GetGuid(), "1.00"), HttpStatusCode.NotFound, "payments.opening_debt_not_found");

        await using var other = await CompanyAsync("pay-stranger");
        await RefusedAsync(PayAsync(other.Client, debt, "1.00"), HttpStatusCode.NotFound, "payments.opening_debt_not_found");
        Assert.Empty(await RowsAsync(company));
    }

    [Fact]
    public async Task A_debt_payment_follows_the_date_and_till_rules()
    {
        await using var company = await CompanyAsync("pay-rules");
        var first = await company.CreateWarehouseAsync();
        var second = await company.CreateWarehouseAsync("SECOND");
        var debt = await DebtAsync(company, await company.CreateCustomerAsync(), "N", "100.00");
        await company.OpenedAsync("10.00", "cash", second, Start.AddDays(2));
        var tomorrow = DateOnly.ParseExact(company.TodayPlus(1), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        async Task RefusesAsync(string code, string amount = "1.00", string method = "bank", DateOnly? date = null, Guid? till = null) =>
            await RefusedAsync(PayAsync(company.Client, debt, amount, method, date, till), HttpStatusCode.BadRequest, code);

        await RefusesAsync("payments.till_required", method: "cash");
        await RefusesAsync("payments.till_invalid", method: "cash", till: Guid.CreateVersion7());
        await RefusesAsync("payments.till_invalid", till: first);
        await RefusesAsync("payments.amount_invalid", "0.00");
        await RefusesAsync("payments.amount_format", "1.001");
        await RefusesAsync("payments.date_future", date: tomorrow);
        await RefusesAsync(MoneyStart.Code, date: Start.AddDays(-1));
        await RefusesAsync(MoneyStart.Code, method: "cash", date: Start.AddDays(1), till: second);

        // A till with no opening figure has no start day of its own; the debt's date still holds.
        await RefusesAsync(MoneyStart.Code, method: "cash", date: Start.AddDays(-1), till: first);
        await RefusedAsync(
            company.PostJsonAsync(Payments, new { openingDebtId = debt, amount = "1.00", method = "bank" }),
            HttpStatusCode.BadRequest,
            "payments.date_invalid");

        await CloseAsync(Start);
        await RefusesAsync("identity.period_closed", date: Start);
        await CloseAsync(Start.AddDays(-1));
        Assert.Empty(await RowsAsync(company));

        // The start date itself is taken, and the named till.
        var paid = await PaidAsync(company, debt, "1.00", "cash", Start, first);
        Assert.Equal(first, paid.GetProperty("warehouseId").GetGuid());

        async Task CloseAsync(DateOnly until) => Assert.Equal(
            HttpStatusCode.NoContent,
            (await company.PutJsonAsync("/api/identity/company/closed-until", new { closedUntil = Text(until) })).StatusCode);
    }

    [Fact]
    public async Task A_member_limited_to_a_shop_sees_only_the_debt_payments_of_its_till()
    {
        await using var company = await CompanyAsync("pay-scope");
        var own = await company.CreateWarehouseAsync("SHOPA");
        var other = await company.CreateWarehouseAsync("SHOPB");
        var debt = await DebtAsync(company, await company.CreateCustomerAsync(), "N", "100.00");
        var ownPayment = (await PaidAsync(company, debt, "1.00", "cash", till: own)).GetProperty("id").GetGuid();
        var otherPayment = (await PaidAsync(company, debt, "2.00", "cash", till: other)).GetProperty("id").GetGuid();
        var bankPayment = (await PaidAsync(company, debt, "3.00")).GetProperty("id").GetGuid();

        var seller = await LocationScopeSetup.MemberAsync(host.Harness, company.Client, "Sales");
        var every = host.Harness.Factory.Services.GetRequiredService<PermissionSet>().All;
        await LocationScopeSetup.GrantAsync(host.Harness, company.Client, seller.Email, [.. every]);
        await LocationScopeSetup.RestrictAsync(host.Harness, seller.Email, own);
        var member = seller.Browser;
        var today = DateOnly.ParseExact(company.Today, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        await RefusedAsync(PayAsync(member, debt, "1.00", "cash", today, own), HttpStatusCode.NotFound, "payments.opening_debt_not_found");
        foreach (var query in new[] { string.Empty, $"?openingDebtId={debt}" })
        {
            var listed = await member.GetFromJsonAsync<JsonElement>(Payments + query, Ct);
            Assert.Equal(ownPayment, Assert.Single(listed.EnumerateArray()).GetProperty("id").GetGuid());
        }

        var file = await member.GetStringAsync($"{Payments}/export?format=csv", Ct);
        Assert.Contains(ownPayment.ToString(), file, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(otherPayment.ToString(), file, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(bankPayment.ToString(), file, StringComparison.OrdinalIgnoreCase);

        await RefusedAsync(UndoAsync(member, otherPayment, today), HttpStatusCode.NotFound, "payments.payment_not_found");
        await RefusedAsync(UndoAsync(member, bankPayment, today), HttpStatusCode.NotFound, "payments.payment_not_found");
        await company.TrackedAsync(() => CreatedAsync(UndoAsync(member, ownPayment, today)));
    }

    [Fact]
    public async Task The_list_the_day_total_and_the_file_carry_the_old_number_and_the_customer()
    {
        await using var company = await CompanyAsync("pay-shown");
        var shop = await company.CreateWarehouseAsync();
        var customer = await company.CreateCustomerAsync("Kappa", "2222222222");
        var debt = await DebtAsync(company, customer, "=1+1", "100.00");
        var second = await DebtAsync(company, customer, "N-2", "100.00");
        var today = DateOnly.ParseExact(company.Today, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var dated = (await PaidAsync(company, debt, "10.00", "cash", today)).GetProperty("id").GetGuid();
        var earlier = (await PaidAsync(company, second, "20.00", "cash", Start)).GetProperty("id").GetGuid();

        void AssertNamed(JsonElement row, Guid of, string number) => Assert.Equal(
            (null, of, number, customer, "Kappa"),
            (Field(row, "invoiceId"), row.GetProperty("openingDebtId").GetGuid(), Field(row, "oldNumber"),
                row.GetProperty("customerId").GetGuid(), Field(row, "customerName")));

        var listed = await RowsAsync(company);
        AssertNamed(listed.Single(row => row.GetProperty("id").GetGuid() == dated), debt, "=1+1");
        AssertNamed(listed.Single(row => row.GetProperty("id").GetGuid() == earlier), second, "N-2");

        var day = await ReadAsync(company, $"/api/payments/day-totals?date={Text(today)}");
        AssertNamed(Assert.Single(day.GetProperty("rows").EnumerateArray()), debt, "=1+1");
        AssertNamed(Assert.Single(day.GetProperty("otherDate").EnumerateArray()), second, "N-2");
        Assert.Equal(("10.00", shop), (
            day.GetProperty("cash").GetProperty("in").GetString(),
            Assert.Single(day.GetProperty("people").EnumerateArray()).GetProperty("warehouseId").GetGuid()));

        // Money taken on a customer order has no invoice either, and is none of the debt's.
        var product = await company.CreateProductAsync(vatRate: "18");
        await company.TakenAsync(await company.AdvanceOrderAsync(customer, shop, product, "4", "25.00"), "40.00");
        Assert.Equal(3, (await RowsAsync(company)).Count);
        Assert.Equal([dated], (await RowsAsync(company, $"?openingDebtId={debt}")).Select(row => row.GetProperty("id").GetGuid()));

        using var response = await company.Client.GetAsync($"{Payments}/export?format=csv&openingDebtId={debt}", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var lines = (await response.Content.ReadAsStringAsync(Ct)).Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.EndsWith("Reason,Order id,Order number,Opening debt id,Old document number,Customer,Opening advance id", lines[0], StringComparison.Ordinal);
        var cells = lines[1].Split(',');
        Assert.Equal((dated.ToString(), string.Empty), (cells[0], cells[2]));
        Assert.Equal([debt.ToString(), "'=1+1", "Kappa"], cells[^4..^1]);
    }

    private static Task<HttpResponseMessage> PayAsync(
        HttpClient browser, Guid debt, string amount, string method = "bank", DateOnly? date = null, Guid? till = null) =>
        BffHarness.PostJsonAsync(
            browser, Payments, new { openingDebtId = debt, amount, method, paymentDate = Text(date ?? Start), warehouseId = till });

    /// <summary>The row of a payment, once the ledger has handled it.</summary>
    private static async Task<JsonElement> PaidAsync(
        SalesHarness company, Guid debt, string amount, string method = "bank", DateOnly? date = null, Guid? till = null)
    {
        JsonElement row = default;
        await company.TrackedAsync(async () => row = await CreatedAsync(PayAsync(company.Client, debt, amount, method, date, till)));
        return row;
    }

    private static async Task<Guid> DebtAsync(SalesHarness company, Guid customer, string number, string amount) =>
        (await SavedAsync(company, Line(customer, number, amount)))[0];

    private static async Task<JsonElement> ReadAsync(SalesHarness company, string path)
    {
        using var response = await company.Client.GetAsync(path, Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task<List<JsonElement>> RowsAsync(SalesHarness company, string query = "") =>
        [.. (await ReadAsync(company, Payments + query)).EnumerateArray()];

    private static string? Field(JsonElement row, string name) => row.GetProperty(name).GetString();

    private static async Task AssertDebtAsync(SalesHarness company, string paid, string remaining)
    {
        var row = Assert.Single((await ReadAsync(company, "/api/payments/opening-debts")).GetProperty("rows").EnumerateArray());
        Assert.Equal((paid, remaining), (Field(row, "paid"), Field(row, "remaining")));
    }

    /// <summary>What customers owe on a day, and that the ledger says the same.</summary>
    private static async Task AssertOwedAsync(SalesHarness company, DateOnly asOf, string total)
    {
        var reconciliation = (await ReadAsync(company, $"/api/reporting/receivables?asOf={Text(asOf)}")).GetProperty("reconciliation");
        Assert.Equal(
            (total, total, "0.00", 0),
            (Field(reconciliation, "subLedger"), Field(reconciliation, "ledger"), Field(reconciliation, "difference"),
                reconciliation.GetProperty("pendingPostings").GetInt32()));
    }

    /// <summary>The one customer's row of the receivables table and the table's totals, which the reconciliation does not read.</summary>
    private static async Task AssertRowAsync(SalesHarness company, DateOnly asOf, Guid customer, string total, string credit = "0.00")
    {
        var report = await ReadAsync(company, $"/api/reporting/receivables?asOf={Text(asOf)}");
        await HomeDebts.AssertAgreeAsync(company.Client, Text(asOf), report);
        var row = Assert.Single(report.GetProperty("rows").EnumerateArray());
        var totals = report.GetProperty("totals");
        Assert.Equal(
            (customer, total, credit, total, credit),
            (row.GetProperty("customerId").GetGuid(), Field(row, "total"), Field(row, "creditBalance"),
                Field(totals, "total"), Field(totals, "creditBalance")));
    }

    private static async Task<string?> TillAsync(SalesHarness company, Guid shop) =>
        Field(
            (await ReadAsync(company, "/api/payments/tills")).GetProperty("rows").EnumerateArray()
                .Single(row => row.GetProperty("warehouseId").GetGuid() == shop),
            "balance");

    /// <summary>What a row of the payment list posted: account, debit less credit and date of each line, debit first.</summary>
    private async Task<List<string>> BookedAsync(SalesHarness company, string sourceType, JsonElement row)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.StringsAsync(
            owner,
            $"""
             SELECT l.account_code || ' ' || (l.debit - l.credit)::text || ' ' || e.date::text
               FROM ledger.journal_lines l JOIN ledger.journal_entries e ON e.id = l.entry_id
              WHERE e.tenant_id = '{company.Tenant.Value}' AND e.source_type = '{sourceType}' AND e.source_event_id = '{row.GetProperty("id").GetGuid()}'
              ORDER BY l.debit DESC
             """,
            Ct);
    }

    private async Task<SalesHarness> CompanyAsync(string prefix)
    {
        var company = SalesHarness.OnHost(host.Harness, prefix, "AZ", "AZN", taxId: "1400057421");
        await company.InitializeAsync();
        await company.StopVatAsync(Text(Start.AddDays(-400)));
        await company.StartedAsync(Start);
        return company;
    }
}
