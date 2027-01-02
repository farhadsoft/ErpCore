using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using static ErpCore.IntegrationTests.Payments.OpeningAdvanceUseTests;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>An old advance given back to its customer as money, and a give-back undone (ERPCO-1076, stage S3).</summary>
public sealed class OpeningAdvanceGiveBackTests(PostgresFixture postgres, RefundHost host)
    : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private const string Advances = "/api/payments/opening-advances";

    private const string AboveLeft = "payments.opening_advance_exceeds_left";

    private const string CashRight = "payments.opening_advance_cash_right";

    private const string InUse = "payments.opening_advance_in_use";

    /// <summary>The day in Baku: the host's clock stands at 20:30 UTC, which is past midnight there.</summary>
    private static readonly DateOnly Today = RefundHost.Today.AddDays(1);

    private static readonly DateOnly Start = Today.AddDays(-9);

    private Guid _shop;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await host.EnsureStartedAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Money_given_back_leaves_the_till_and_the_advance_and_every_reader_agrees()
    {
        await using var company = await CompanyAsync("back-books");
        var customer = await company.CreateCustomerAsync();
        var advance = await AdvanceAsync(company, customer, "80.00", "AV-1");

        var givenBack = await GivenBackAsync(company, advance, "30.00", "cash");

        Assert.Equal(
            (advance, JsonValueKind.Null, "refund", "cash", "-30.00", Text(Today), _shop, "Customer left"),
            (givenBack.GetProperty("openingAdvanceId").GetGuid(), givenBack.GetProperty("orderId").ValueKind, Field(givenBack, "kind"), Field(givenBack, "method"),
                Field(givenBack, "amount"), Field(givenBack, "date"), givenBack.GetProperty("warehouseId").GetGuid(), Field(givenBack, "reason")));
        Assert.Equal([$"543 30.00 {Text(Today)}", $"221 -30.00 {Text(Today)}"], await BookedAsync(company, "payments.advance_refund", Id(givenBack)));

        var row = Assert.Single(await RowsAsync(company));
        Assert.Equal(("80.00", "50.00", 0), (Field(row, "amount"), Field(row, "left"), row.GetProperty("uses").GetArrayLength()));
        var kept = Assert.Single(row.GetProperty("giveBacks").EnumerateArray());
        Assert.Equal(
            (Id(givenBack), "cash", "30.00", Text(Today), _shop),
            (Id(kept), Field(kept, "method"), Field(kept, "amount"), Field(kept, "date"), kept.GetProperty("warehouseId").GetGuid()));
        Assert.Equal([(advance, "50.00")], await HeldAsync(company, Today));
        Assert.Equal([(advance, "80.00")], await HeldAsync(company, Today.AddDays(-1)));

        Assert.Equal("170.00", await TillAsync(company.Client));
        Assert.Equal("30.00", Field(await ReadAsync(company, $"/api/payments/tills/today?warehouseId={_shop}"), "advancesBack"));
        var day = await ReadAsync(company, $"/api/payments/day-totals?date={Text(Today)}");
        Assert.Equal("30.00", Field(day.GetProperty("cash"), "back"));
        Assert.Equal("0.00", Field(day.GetProperty("paidFromAdvances"), "total"));
        AssertNamed(Assert.Single(day.GetProperty("rows").EnumerateArray()), advance, "advance_refund");
        AssertNamed(await PaymentAsync(company.Client, Id(givenBack)), advance, "advance_refund");

        var file = await company.Client.GetStringAsync("/api/payments/payments/export?format=csv&method=cash", Ct);
        var line = Assert.Single(file.Split('\n'), text => text.Contains(Id(givenBack).ToString(), StringComparison.Ordinal)).TrimEnd('\r');
        Assert.EndsWith($",AV-1,Acme Sp. z o.o.,{advance}", line, StringComparison.Ordinal);

        await AssertMonthAsync(company, "50.00");
        await AssertCustomerAsync(company, customer, total: "0.00", oldAdvance: "50.00");
    }

    [Fact]
    public async Task A_give_back_is_undone_once_and_only_then_can_the_advance_be_taken_back()
    {
        await using var company = await CompanyAsync("back-undo");
        var customer = await company.CreateCustomerAsync();
        var advance = await AdvanceAsync(company, customer, "80.00", "AV-1");
        var givenBack = Id(await GivenBackAsync(company, advance, "80.00", "bank"));
        Assert.Equal("0.00", Field(Assert.Single(await RowsAsync(company)), "left"));
        Assert.Empty(await HeldAsync(company, Today));

        // The refusal says on which day money went back, and no sum.
        using (var refused = await ReverseAsync(company.Client, advance))
        {
            var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal((HttpStatusCode.Conflict, InUse, "AV-1"), (refused.StatusCode, Field(problem, "code"), Field(problem, "advance")));
            Assert.Equal([Text(Today)], problem.GetProperty("givenBackOn").EnumerateArray().Select(date => date.GetString()));
            Assert.Equal(0, problem.GetProperty("invoices").GetArrayLength());
            Assert.DoesNotMatch(@"\d\.\d\d", Field(problem, "title")!);
        }

        await RefusedAsync(company.UndoAdvanceAsync(givenBack, null), HttpStatusCode.BadRequest, "payments.reason_invalid");

        // A customer switched off since is still theirs, and the undo is allowed.
        await OwnerAsync($"UPDATE parties.parties SET is_active = false WHERE id = '{customer}'");
        JsonElement undone = default;
        await company.TrackedAsync(async () => undone = await CreatedAsync(company.UndoAdvanceAsync(givenBack)));

        Assert.Equal(
            ("80.00", givenBack, advance, "bank"),
            (Field(undone, "amount"), undone.GetProperty("reversesId").GetGuid(), undone.GetProperty("openingAdvanceId").GetGuid(), Field(undone, "method")));
        Assert.Equal([$"223 80.00 {Text(Today)}", $"543 -80.00 {Text(Today)}"], await BookedAsync(company, "payments.advance_reversal", Id(undone)));
        var row = Assert.Single(await RowsAsync(company));
        Assert.Equal(("80.00", 0), (Field(row, "left"), row.GetProperty("giveBacks").GetArrayLength()));
        AssertNamed(await PaymentAsync(company.Client, Id(undone)), advance, "advance_refund_undo");
        await AssertMonthAsync(company, "80.00");

        await RefusedAsync(company.UndoAdvanceAsync(givenBack), HttpStatusCode.Conflict, "payments.already_reversed");
        await RefusedAsync(company.UndoAdvanceAsync(Id(undone)), HttpStatusCode.UnprocessableEntity, "payments.not_reversible");
        await company.TrackedAsync(() => CreatedAsync(ReverseAsync(company.Client, advance)));
        await RefusedAsync(GiveBackAsync(company.Client, advance, "1.00", "bank"), HttpStatusCode.Conflict, "payments.already_reversed");
        await AssertMonthAsync(company, "0.00");
    }

    [Fact]
    public async Task What_is_wrong_is_said_at_once_and_nothing_is_written()
    {
        await using var company = await CompanyAsync("back-refused");
        var customer = await company.CreateCustomerAsync();
        var advance = await AdvanceAsync(company, customer, "50.00", "AV-1");

        await RefusedAsync(GiveBackAsync(company.Client, advance, "0.00", "bank"), HttpStatusCode.BadRequest, "payments.amount_invalid");
        await RefusedAsync(GiveBackAsync(company.Client, advance, "1,250", "bank"), HttpStatusCode.BadRequest, "payments.amount_mark");
        await RefusedAsync(GiveBackAsync(company.Client, advance, "1.00", "cheque"), HttpStatusCode.BadRequest, "payments.method_invalid");
        await RefusedAsync(GiveBackAsync(company.Client, advance, "1.00", "bank", reason: null), HttpStatusCode.BadRequest, "payments.reason_invalid");
        await RefusedAsync(GiveBackAsync(company.Client, Guid.CreateVersion7(), "1.00", "bank"), HttpStatusCode.NotFound, "payments.opening_advance_not_found");
        await AssertRefusalAsync(await GiveBackAsync(company.Client, advance, "50.01", "bank"), AboveLeft, cashRefused: false, "/amount");

        // Nobody knows how the old program was paid, so cash needs the right to undo payments; both faults come in one answer.
        var seller = await LocationScopeSetup.MemberAsync(host.Harness, company.Client, "Sales");
        await AssertRefusalAsync(await GiveBackAsync(seller.Browser, advance, "10.00", "cash"), CashRight, cashRefused: true, "/method");
        await AssertRefusalAsync(await GiveBackAsync(seller.Browser, advance, "50.01", "cash"), AboveLeft, cashRefused: true, "/amount", "/method");

        // The row that took an advance back holds no money.
        var wrong = await AdvanceAsync(company, customer, "5.00", "AV-9");
        JsonElement undo = default;
        await company.TrackedAsync(async () => undo = await CreatedAsync(ReverseAsync(company.Client, wrong)));
        await RefusedAsync(GiveBackAsync(company.Client, Id(undo), "1.00", "bank"), HttpStatusCode.UnprocessableEntity, "payments.opening_advance_is_undo");
        Assert.Equal(0, await GiveBacksAsync(company));

        await company.TrackedAsync(() => CreatedAsync(GiveBackAsync(seller.Browser, advance, "10.00", "bank")));
        Assert.Equal(1, await GiveBacksAsync(company));
    }

    [Fact]
    public async Task An_advance_that_is_not_in_the_books_yet_is_not_given_back()
    {
        await using var company = await CompanyAsync("back-unbooked");
        var customer = await company.CreateCustomerAsync();
        var advance = Guid.CreateVersion7();
        await OwnerAsync($"""
            INSERT INTO payments.customer_opening_advances
              (id, tenant_id, customer_id, old_number, document_date, amount, currency, entry_date, created_at, created_by)
            VALUES ('{advance}', '{company.Tenant.Value}', '{customer}', 'N', '{Text(Start.AddDays(-30))}', 5.00, 'AZN', '{Text(Start)}', now(), gen_random_uuid())
            """);

        await RefusedAsync(GiveBackAsync(company.Client, advance, "1.00", "bank"), HttpStatusCode.Conflict, "payments.original_not_booked");
    }

    [Fact]
    public async Task At_once_no_more_is_given_back_than_is_held_nor_is_the_advance_taken_back_under_it()
    {
        await using var company = await CompanyAsync("back-race");
        var customer = await company.CreateCustomerAsync();
        var key = $"opening_advance:{company.Tenant.Value}:{customer}";
        var advance = await AdvanceAsync(company, customer, "80.00", "AV-1");

        await CustomerOpeningDebtTests.AssertOneOfTwoAsync(
            await CustomerOpeningDebtTests.QueuedAsync(
                company, key, () => GiveBackAsync(company.Client, advance, "50.00", "bank"), () => GiveBackAsync(company.Client, advance, "50.00", "bank")),
            AboveLeft);
        var row = Assert.Single(await RowsAsync(company));
        Assert.Equal("30.00", Field(row, "left"));

        var other = await AdvanceAsync(company, customer, "10.00", "AV-2");
        await CustomerOpeningDebtTests.AssertOneOfTwoAsync(
            await CustomerOpeningDebtTests.QueuedAsync(
                company, key, () => GiveBackAsync(company.Client, other, "10.00", "bank"), () => ReverseAsync(company.Client, other)),
            InUse);

        // Two undos of one give-back: the second finds the first.
        var givenBack = Id(row.GetProperty("giveBacks")[0]);
        await CustomerOpeningDebtTests.AssertOneOfTwoAsync(
            await CustomerOpeningDebtTests.QueuedAsync(company, key, () => company.UndoAdvanceAsync(givenBack), () => company.UndoAdvanceAsync(givenBack)),
            "payments.already_reversed");
    }

    [Fact]
    public async Task Another_customers_advances_are_neither_waited_for_nor_changed()
    {
        await using var company = await CompanyAsync("back-apart");
        var customer = await company.CreateCustomerAsync();
        var stranger = await company.CreateCustomerAsync("Other MMC", "2222222222");
        var givenBack = Id(await GivenBackAsync(company, await AdvanceAsync(company, customer, "20.00", "AV-1"), "20.00", "bank"));
        var others = await AdvanceAsync(company, stranger, "70.00", "AV-2");
        await GivenBackAsync(company, others, "30.00", "bank");

        // Somebody works on the other customer's advances for as long as this takes.
        await using (var holder = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            await TestDatabase.ExecuteAsync(
                holder, $"SELECT pg_advisory_lock(hashtext('opening_advance:{company.Tenant.Value}:{stranger}'))", Ct);
            await company.TrackedAsync(() => CreatedAsync(company.UndoAdvanceAsync(givenBack).WaitAsync(TimeSpan.FromSeconds(20), Ct)));
        }

        var rows = await RowsAsync(company);
        Assert.Equal([("AV-1", "20.00"), ("AV-2", "40.00")], rows.Select(row => (Field(row, "number"), Field(row, "left"))).Order());
    }

    /// <summary>A row of an advance is never dated before another one of it, or a day in between would hold less than nothing.</summary>
    [Fact]
    public async Task Nothing_is_dated_before_the_latest_row_of_its_advance()
    {
        await using var company = await CompanyAsync("back-dates");
        var customer = await company.CreateCustomerAsync();
        var advance = await AdvanceAsync(company, customer, "100.00", "AV-1");
        var first = Id(await GivenBackAsync(company, advance, "40.00", "bank"));
        var later = Today.AddDays(2);
        await OwnerAsync($"""
            SET session_replication_role = replica;
            UPDATE payments.order_advances SET date = '{Text(later)}' WHERE id = '{first}';
            SET session_replication_role = DEFAULT;
            """);

        Assert.Equal(Text(later), Field(await GivenBackAsync(company, advance, "10.00", "bank"), "date"));
        Assert.Equal(Text(later), Field(await CreatedAsync(company.UndoAdvanceAsync(first)), "date"));
    }

    [Fact]
    public async Task A_member_limited_to_a_shop_gives_nothing_back_and_reads_no_customer_while_the_till_still_agrees()
    {
        await using var company = await CompanyAsync("back-rights");
        var customer = await company.CreateCustomerAsync();
        var advance = await AdvanceAsync(company, customer, "50.00", "AV-1");
        var givenBack = Id(await GivenBackAsync(company, advance, "20.00", "cash"));

        var limited = await LocationScopeSetup.MemberAsync(host.Harness, company.Client, "Accountant");
        await LocationScopeSetup.RestrictAsync(host.Harness, limited.Email, _shop);
        await RefusedAsync(GiveBackAsync(limited.Browser, advance, "1.00", "cash", _shop), HttpStatusCode.Forbidden, "access.out_of_scope");
        await RefusedAsync(AdvanceCalls.UndoAdvanceAsync(limited.Browser, givenBack), HttpStatusCode.NotFound, "payments.advance_not_found");

        // The cash left the member's own till, so it counts there; whose it was is not theirs to know.
        Assert.Equal("180.00", await TillAsync(limited.Browser));
        var day = await limited.Browser.GetFromJsonAsync<JsonElement>($"/api/payments/day-totals?date={Text(Today)}&warehouseId={_shop}", Ct);
        Assert.Equal("20.00", Field(day.GetProperty("cash"), "back"));
        var shown = Assert.Single(day.GetProperty("rows").EnumerateArray());
        Assert.Equal(Id(shown), givenBack);
        Assert.All(
            ["openingAdvanceId", "oldNumber", "customerId", "customerName", "orderId", "orderNumber"],
            name => Assert.Equal(JsonValueKind.Null, shown.GetProperty(name).ValueKind));
        Assert.DoesNotContain(customer.ToString(), day.GetRawText(), StringComparison.OrdinalIgnoreCase);
        var list = await limited.Browser.GetStringAsync("/api/payments/payments", Ct);
        Assert.DoesNotContain(givenBack.ToString(), list, StringComparison.OrdinalIgnoreCase);

        await using var other = await CompanyAsync("back-other");
        await RefusedAsync(GiveBackAsync(other.Client, advance, "1.00", "bank"), HttpStatusCode.NotFound, "payments.opening_advance_not_found");
        await RefusedAsync(other.UndoAdvanceAsync(givenBack), HttpStatusCode.NotFound, "payments.advance_not_found");
        Assert.Equal(1, await GiveBacksAsync(company));
    }

    private static Task<HttpResponseMessage> GiveBackAsync(
        HttpClient browser, Guid advance, string amount, string method, Guid? till = null, string? reason = "Customer left") =>
        BffHarness.PostJsonAsync(browser, $"{Advances}/{advance}/refunds", new { method, amount, reason, warehouseId = till }, Key());

    /// <summary>The give-back, once the ledger has handled it.</summary>
    private static async Task<JsonElement> GivenBackAsync(SalesHarness company, Guid advance, string amount, string method)
    {
        JsonElement row = default;
        await company.TrackedAsync(async () => row = await CreatedAsync(GiveBackAsync(company.Client, advance, amount, method)));
        return row;
    }

    /// <summary>The refusal names the advance and the customer, has a line for each field at fault and says no sum.</summary>
    private static async Task AssertRefusalAsync(HttpResponseMessage refused, string code, bool cashRefused, params string[] fields)
    {
        using (refused)
        {
            var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal((HttpStatusCode.Conflict, code), (refused.StatusCode, Field(problem, "code")));
            Assert.Equal(("AV-1", cashRefused), (Field(problem, "advance"), problem.GetProperty("cashRefused").GetBoolean()));
            Assert.False(string.IsNullOrEmpty(Field(problem, "customer")));
            Assert.Equal(fields, problem.GetProperty("errors").EnumerateObject().Select(error => error.Name).Order(StringComparer.Ordinal));
            Assert.DoesNotMatch(@"\d\.\d\d", Field(problem, "title")!);
        }
    }

    private static void AssertNamed(JsonElement row, Guid advance, string kind) =>
        Assert.Equal(
            (advance, "AV-1", kind, JsonValueKind.Null),
            (row.GetProperty("openingAdvanceId").GetGuid(), Field(row, "oldNumber"), Field(row, "kind"), row.GetProperty("orderId").ValueKind));

    private static async Task<JsonElement> PaymentAsync(HttpClient browser, Guid row)
    {
        var list = await browser.GetFromJsonAsync<JsonElement>("/api/payments/payments", Ct);
        var rows = list.ValueKind == JsonValueKind.Array ? list : list.GetProperty("items");
        return Assert.Single(rows.EnumerateArray(), payment => Id(payment) == row);
    }

    /// <summary>The cash in the shop's till.</summary>
    private async Task<string?> TillAsync(HttpClient browser)
    {
        var tills = await browser.GetFromJsonAsync<JsonElement>("/api/payments/tills", Ct);
        return Field(
            Assert.Single(
                tills.GetProperty("rows").EnumerateArray(),
                till => till.GetProperty("warehouseId").ValueKind != JsonValueKind.Null && till.GetProperty("warehouseId").GetGuid() == _shop),
            "balance");
    }

    /// <summary>A company in Azerbaijan that pays no VAT and started nine days ago, with one shop and 200.00 in its till.</summary>
    private async Task<SalesHarness> CompanyAsync(string prefix)
    {
        var company = SalesHarness.OnHost(host.Harness, prefix, "AZ", "AZN", taxId: "1400057421");
        await company.InitializeAsync();
        await company.StopVatAsync(Text(Start.AddDays(-400)));
        await company.StartedAsync(Start);
        _shop = await company.CreateWarehouseAsync();
        await company.OpenedAsync("200.00", shop: _shop, date: Start);
        return company;
    }

    private async Task<long> GiveBacksAsync(SalesHarness company)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM payments.order_advances WHERE tenant_id = '{company.Tenant.Value}'", Ct);
    }

    private async Task OwnerAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, sql, Ct);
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
