using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Reporting;
using ErpCore.IntegrationTests.Sales;
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// Money held on a customer order pays the order's invoice when it is posted (decision 80): how much, dated when, and how it is taken back.
/// An Azerbaijani company that pays no VAT sells 4 pieces at 25.00, so an order is worth 100.00.
/// </summary>
public sealed class OrderAdvanceInvoiceTests(PostgresFixture postgres, RefundHost host)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<RefundHost>
{
    private SalesHarness _sales = null!;

    private Guid _shop;

    private Guid _customer;

    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _sales = SalesHarness.OnHost(host.Harness, "advance-invoice", "AZ", "AZN");
        await _sales.InitializeAsync();
        _shop = await _sales.CreateWarehouseAsync();
        _customer = await _sales.CreateCustomerAsync();
        _product = await _sales.CreateProductAsync(vatRate: "18");
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(_shop, _product, 100m, 10m));
        await _sales.StopVatAsync("2026-01-01");
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Theory]
    [InlineData("30.00", "30.00", "70.00")]
    [InlineData("100.00", "100.00", "0.00")]
    public async Task Posting_uses_what_is_held_and_the_invoice_owes_the_rest(string held, string used, string owed)
    {
        var order = await OrderAsync();
        await _sales.TrackedAsync(() => _sales.TakenAsync(order, held));

        var (invoice, application) = await _sales.UsedAsync(order, "4");

        await AssertOwedAsync(invoice, used, owed);
        var money = await _sales.AdvancesAsync(order);
        Assert.Equal(("0.00", "0.00"), (Text(money, "held"), Text(money, "canTake")));
        var row = Assert.Single(money.GetProperty("applications").EnumerateArray());
        Assert.Equal((order, invoice, _sales.Today, used), (row.GetProperty("orderId").GetGuid(), row.GetProperty("invoiceId").GetGuid(), Text(row, "date"), Text(row, "amount")));

        var amount = decimal.Parse(used, CultureInfo.InvariantCulture);
        await AssertBookedAsync("payments.advance_application", application, ("543", amount), ("211", -amount));
        AssertAgrees(await ReportAsync(_sales.Today), 100m - amount);
        var changes = Assert.Single(await StringsAsync(
            $"SELECT changes::text FROM audit.entries WHERE tenant_id = '{_sales.Tenant.Value}' AND entity_type = 'AdvanceApplication' AND entity_id = '{application}' AND action = 'advance.apply'"));
        Assert.Contains(order.ToString(), changes, StringComparison.Ordinal);
        Assert.DoesNotContain(used, changes, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Goods_that_are_not_the_orders_are_not_paid_with_its_money()
    {
        var service = await _sales.CreateProductAsync("S-1", "service", "18");
        var order = await OrderAsync();
        await _sales.TakenAsync(order, "100.00");
        var invoice = await _sales.SoldAsync(order, "4");
        await EditAsync(invoice, Line(service, "4", "25.00"));

        await PostedAsync(invoice);

        await AssertOwedAsync(invoice, "0.00", "100.00");
        var money = await _sales.AdvancesAsync(order);
        Assert.Equal("100.00", Text(money, "held"));
        Assert.Empty(money.GetProperty("applications").EnumerateArray());
    }

    [Fact]
    public async Task An_invoice_worth_nothing_uses_nothing()
    {
        var order = await OrderAsync();
        await _sales.TakenAsync(order, "100.00");
        var invoice = await _sales.SoldAsync(order, "4", "0.00");

        await PostedAsync(invoice);

        var money = await _sales.AdvancesAsync(order);
        Assert.Equal("100.00", Text(money, "held"));
        Assert.Empty(money.GetProperty("applications").EnumerateArray());
    }

    [Fact]
    public async Task A_dearer_price_and_extra_pieces_are_paid_at_the_counter()
    {
        var order = await OrderAsync();
        await _sales.TakenAsync(order, "100.00");
        var invoice = await _sales.SoldAsync(order, "4");
        await EditAsync(invoice, Line(_product, "6", "30.00"));
        await AssertToPayAsync(invoice, "100.00", "80.00");

        await PostedAsync(invoice);

        await AssertOwedAsync(invoice, "100.00", "80.00");
    }

    [Fact]
    public async Task Two_lines_of_one_product_are_matched_by_their_price_first()
    {
        // 2 at 10.00 and 2 at 40.00; the invoice names the dear ones first and only them, so they are worth their own 80.00.
        var order = Id(await CreatedAsync(_sales.PostJsonAsync(
            "/api/sales/orders",
            new { customerId = _customer, orderDate = _sales.Today, warehouseId = _shop, lines = new[] { Line(_product, "2", "10.00"), Line(_product, "2", "40.00") } })));
        await _sales.TakenAsync(order, "100.00");
        var invoice = Id(await CreatedAsync(_sales.SellAsync(_sales.Client, order, "2", line: 1)));

        await PostedAsync(invoice);

        await AssertOwedAsync(invoice, "80.00", "0.00");
        Assert.Equal("20.00", Text(await _sales.AdvancesAsync(order), "held"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Two_drafts_never_use_the_same_ordered_pieces_twice(bool widerFirst)
    {
        var order = await OrderAsync();
        await _sales.TakenAsync(order, "100.00");
        var wider = await _sales.SoldAsync(order, "2");
        var other = await _sales.SoldAsync(order, "2");
        await EditAsync(wider, Line(_product, "4", "25.00"));

        await PostedAsync(widerFirst ? wider : other);
        await PostedAsync(widerFirst ? other : wider);

        await AssertOwedAsync(wider, widerFirst ? "100.00" : "50.00", widerFirst ? "0.00" : "50.00");
        await AssertOwedAsync(other, widerFirst ? "0.00" : "50.00", widerFirst ? "50.00" : "0.00");
        Assert.Equal("0.00", Text(await _sales.AdvancesAsync(order), "held"));
    }

    [Fact]
    public async Task A_posting_that_fails_afterwards_leaves_the_money_on_the_order()
    {
        var scarce = await _sales.CreateProductAsync("P-SCARCE", vatRate: "18");
        var order = await _sales.AdvanceOrderAsync(_customer, _shop, scarce, "4", "25.00");
        await _sales.TakenAsync(order, "100.00");
        var invoice = await _sales.SoldAsync(order, "4");

        await _sales.TrackedAsync(() => RefusedAsync(_sales.PostAsync(invoice), HttpStatusCode.Conflict, "inventory.insufficient_stock"));

        var money = await _sales.AdvancesAsync(order);
        Assert.Equal("100.00", Text(money, "held"));
        Assert.Empty(money.GetProperty("applications").EnumerateArray());
        Assert.Equal(0, await CountAsync("ledger.journal_entries", "source_type = 'payments.advance_application'"));
        Assert.Equal(0, await CountAsync("audit.entries", "action = 'advance.apply'"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Money_given_back_while_the_invoice_is_posted_is_used_once(bool postFirst)
    {
        var order = await OrderAsync();
        await _sales.TakenAsync(order, "100.00");
        var invoice = await _sales.SoldAsync(order, "4");
        Func<Task<HttpResponseMessage>> post = () => _sales.PostAsync(invoice);
        Func<Task<HttpResponseMessage>> giveBack = () => _sales.GiveBackAsync(order, "100.00");

        var answers = postFirst ? await _sales.QueuedAsync(order, post, giveBack) : await _sales.QueuedAsync(order, giveBack, post);

        if (postFirst)
        {
            Assert.Equal(HttpStatusCode.OK, answers[0].StatusCode);
            await RefusedAsync(Task.FromResult(answers[1]), HttpStatusCode.Conflict, "payments.exceeds_held");
        }
        else
        {
            Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK), (answers[0].StatusCode, answers[1].StatusCode));
        }

        await AssertOwedAsync(invoice, postFirst ? "100.00" : "0.00", postFirst ? "0.00" : "100.00");
        Assert.Equal("0.00", Text(await _sales.AdvancesAsync(order), "held"));
    }

    [Theory]
    [InlineData("customer_id", "sales.order_advance_customer_mismatch")]
    [InlineData("warehouse_id", "sales.order_advance_other_shop")]
    public async Task While_money_is_held_the_orders_invoice_keeps_its_customer_and_shop(string column, string code)
    {
        var other = column == "customer_id"
            ? await _sales.CreateCustomerAsync("Beta", "2222222222")
            : await _sales.CreateWarehouseAsync("SECOND");
        if (column == "warehouse_id")
        {
            await _sales.TrackedAsync(() => _sales.ReceiveAsync(other, _product, 10m, 10m));
        }

        var order = await OrderAsync();
        var taken = await _sales.TakenAsync(order, "10.00");
        var invoice = await _sales.SoldAsync(order, "4");

        // The screens keep both as the order says; what the database holds is what posting must read.
        await OwnerAsync($"UPDATE sales.invoices SET {column} = '{other}' WHERE id = '{invoice}'");

        await RefusedAsync(_sales.PostAsync(invoice), HttpStatusCode.Conflict, code);
        Assert.Equal("10.00", Text(await _sales.AdvancesAsync(order), "held"));

        // Without money on the order nothing is refused.
        await CreatedAsync(_sales.UndoAdvanceAsync(taken));
        await PostedAsync(invoice);
    }

    [Fact]
    public async Task Money_is_never_used_on_a_day_before_it_was_taken()
    {
        var yesterday = _sales.TodayPlus(-1);
        var order = await _sales.AdvanceOrderAsync(_customer, _shop, _product, "4", "25.00", yesterday);
        await _sales.TrackedAsync(() => _sales.TakenAsync(order, "100.00"));

        await _sales.UsedAsync(order, "4", yesterday);

        var row = Assert.Single((await _sales.AdvancesAsync(order)).GetProperty("applications").EnumerateArray());
        Assert.Equal(_sales.Today, Text(row, "date"));
        AssertAgrees(await ReportAsync(yesterday), 100m);
        AssertAgrees(await ReportAsync(_sales.Today), 0m);
    }

    [Fact]
    public async Task Money_used_by_mistake_is_taken_back_and_given_back()
    {
        var order = await OrderAsync();
        await _sales.TrackedAsync(() => _sales.TakenAsync(order, "100.00"));
        var (invoice, application) = await _sales.UsedAsync(order, "4");
        await RefusedAsync(_sales.GiveBackAsync(order, "0.01"), HttpStatusCode.Conflict, "payments.exceeds_held");

        var takenBack = Guid.Empty;
        await _sales.TrackedAsync(async () =>
        {
            var row = await CreatedAsync(_sales.TakeBackAsync(application));
            Assert.Equal(
                ("-100.00", _sales.Today, application, "Wrong order"),
                (Text(row, "amount"), Text(row, "date"), row.GetProperty("reversesId").GetGuid(), Text(row, "reason")));
            takenBack = Id(row);
        });

        await AssertOwedAsync(invoice, "0.00", "100.00");
        var money = await _sales.AdvancesAsync(order);
        Assert.Equal("100.00", Text(money, "held"));
        Assert.Equal(
            takenBack,
            money.GetProperty("applications").EnumerateArray().Single(row => Id(row) == application).GetProperty("reversedById").GetGuid());
        await AssertBookedAsync("payments.advance_unapply", takenBack, ("211", 100m), ("543", -100m));
        AssertAgrees(await ReportAsync(_sales.Today), 100m);
        var changes = Assert.Single(await StringsAsync(
            $"SELECT changes::text FROM audit.entries WHERE tenant_id = '{_sales.Tenant.Value}' AND entity_id = '{takenBack}' AND action = 'advance.unapply'"));
        Assert.DoesNotContain("Wrong order", changes, StringComparison.Ordinal);

        await _sales.TrackedAsync(() => _sales.GivenBackAsync(order, "100.00"));
        Assert.Equal("0.00", Text(await _sales.AdvancesAsync(order), "held"));
        AssertAgrees(await ReportAsync(_sales.Today), 100m);

        await RefusedAsync(_sales.TakeBackAsync(application), HttpStatusCode.Conflict, "payments.already_reversed");
        await RefusedAsync(_sales.TakeBackAsync(takenBack), HttpStatusCode.UnprocessableEntity, "payments.not_reversible");
        await RefusedAsync(_sales.TakeBackAsync(Guid.NewGuid()), HttpStatusCode.NotFound, "payments.advance_not_found");
        await RefusedAsync(_sales.TakeBackAsync(application, " "), HttpStatusCode.BadRequest, "payments.reason_invalid");
    }

    [Fact]
    public async Task What_an_invoice_used_two_at_once_take_back_once()
    {
        var order = await OrderAsync();
        await _sales.TakenAsync(order, "100.00");
        var (invoice, application) = await _sales.UsedAsync(order, "4");

        var answers = await _sales.QueuedAsync(order, () => _sales.TakeBackAsync(application), () => _sales.TakeBackAsync(application));

        Assert.Equal(HttpStatusCode.Created, answers[0].StatusCode);
        await RefusedAsync(Task.FromResult(answers[1]), HttpStatusCode.Conflict, "payments.already_reversed");
        await AssertOwedAsync(invoice, "0.00", "100.00");
    }

    [Fact]
    public async Task Goods_that_come_back_are_refunded_and_the_refund_keeps_the_money_on_the_invoice()
    {
        var order = await OrderAsync();
        await _sales.TrackedAsync(() => _sales.TakenAsync(order, "100.00"));
        var (invoice, application) = await _sales.UsedAsync(order, "4");
        var line = Id((await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{invoice}", Ct)).GetProperty("lines")[0]);
        var note = Id(await CreatedAsync(_sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = _sales.Today, lines = new[] { new { invoiceLineId = line, quantity = "4" } } })));
        await PostedAsync(note);
        Assert.Equal("100.00", Text(await ReceivableAsync(invoice), "refundable"));

        var posted = new PostedInvoice(invoice, line);
        var refund = Guid.Empty;
        await _sales.TrackedAsync(async () => refund = Id(await CreatedAsync(RefundCompany.RefundAsync(_sales.Client, posted, "100.00", "cash"))));
        AssertAgrees(await ReportAsync(_sales.Today), 0m);
        await RefusedAsync(_sales.TakeBackAsync(application), HttpStatusCode.Conflict, "payments.undo_refund_first");

        await CreatedAsync(RefundCompany.UndoRefundAsync(_sales.Client, refund, DateOnly.ParseExact(_sales.Today, "yyyy-MM-dd", CultureInfo.InvariantCulture)));
        await CreatedAsync(_sales.TakeBackAsync(application));
        Assert.Equal("100.00", Text(await _sales.AdvancesAsync(order), "held"));
    }

    [Fact]
    public async Task A_marked_order_does_not_get_its_money_back_from_an_invoice()
    {
        var order = await OrderAsync();
        await _sales.TakenAsync(order, "50.00");
        var (_, application) = await _sales.UsedAsync(order, "2");

        // Part of it is sold and nothing is held, so the rest may be closed by the mark.
        Assert.Equal(HttpStatusCode.OK, (await _sales.PostJsonAsync($"/api/sales/orders/{order}/mark-for-deletion", new { })).StatusCode);

        await RefusedAsync(_sales.TakeBackAsync(application), HttpStatusCode.Conflict, "sales.order_marked");

        Assert.Equal(HttpStatusCode.OK, (await _sales.PostJsonAsync($"/api/sales/orders/{order}/unmark-for-deletion", new { })).StatusCode);
        await CreatedAsync(_sales.TakeBackAsync(application));
    }

    [Fact]
    public async Task A_seller_posts_the_invoice_and_someone_with_the_right_takes_the_money_back()
    {
        var order = await OrderAsync();
        await _sales.TakenAsync(order, "100.00");
        var (_, application) = await _sales.UsedAsync(order, "4");
        var seller = await MemberAsync(host.Harness, _sales.Client, "Sales");
        var accountant = await MemberAsync(host.Harness, _sales.Client, "Accountant");

        Assert.Equal(HttpStatusCode.Forbidden, (await AdvanceCalls.TakeBackAsync(seller.Browser, application)).StatusCode);
        await CreatedAsync(AdvanceCalls.TakeBackAsync(accountant.Browser, application));
    }

    [Fact]
    public async Task The_draft_says_what_is_left_to_pay_as_posting_then_makes_it_and_only_to_those_who_see_payments()
    {
        var order = await OrderAsync();
        await _sales.TakenAsync(order, "30.00");
        var invoice = await _sales.SoldAsync(order, "4");
        var blind = await MemberAsync(host.Harness, _sales.Client, "Warehouse");
        await GrantAsync(host.Harness, _sales.Client, blind.Email, ["sales.read"]);

        await AssertToPayAsync(invoice, "30.00", "70.00");
        AssertAbsent(await ReadAsync(blind.Browser));

        await PostedAsync(invoice);
        await AssertOwedAsync(invoice, "30.00", "70.00");
        AssertAbsent(await ReadAsync(_sales.Client));

        Task<JsonElement> ReadAsync(HttpClient browser) => browser.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{invoice}", Ct)!;

        static void AssertAbsent(JsonElement answer) =>
            Assert.DoesNotContain(answer.EnumerateObject(), field => field.Name is "advanceToApply" or "toPay");
    }

    private static object Line(Guid product, string quantity, string unitPrice) => new { productId = product, quantity, unitPrice, discountPercent = "0" };

    private Task<Guid> OrderAsync() => _sales.AdvanceOrderAsync(_customer, _shop, _product, "4", "25.00");

    private async Task PostedAsync(Guid document) => await _sales.TrackedAsync(() => _sales.PostAndReadAsync(document));

    /// <summary>Saves the draft invoice with other lines, as its screen does.</summary>
    private async Task EditAsync(Guid invoice, params object[] lines)
    {
        var read = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{invoice}", Ct);
        var saved = await _sales.PutJsonAsync($"/api/sales/invoices/{invoice}", new
        {
            customerId = _customer,
            issueDate = _sales.Today,
            warehouseId = _shop,
            version = read.GetProperty("version").GetInt32(),
            lines,
        });
        Assert.True(saved.StatusCode == HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(Ct));
    }

    private async Task AssertToPayAsync(Guid invoice, string advance, string toPay)
    {
        var draft = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{invoice}", Ct);
        Assert.Equal((advance, toPay), (Text(draft, "advanceToApply"), Text(draft, "toPay")));
    }

    private async Task AssertOwedAsync(Guid invoice, string paid, string outstanding)
    {
        var receivable = await ReceivableAsync(invoice);
        Assert.Equal((paid, outstanding), (Text(receivable, "paid"), Text(receivable, "outstanding")));
    }

    private Task<JsonElement> ReceivableAsync(Guid invoice) => ReadAsync($"/api/payments/receivables/{invoice}");

    private async Task<JsonElement> ReportAsync(string asOf)
    {
        var report = await ReadAsync($"/api/reporting/receivables?asOf={asOf}");
        await HomeDebts.AssertAgreeAsync(_sales.Client, asOf, report);
        return report;
    }

    private async Task<JsonElement> ReadAsync(string path)
    {
        var response = await _sales.Client.GetAsync(path, Ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    /// <summary>What the invoices say customers owe is what the ledger's account says and what the open invoices add up to: <paramref name="balance"/>.</summary>
    private static void AssertAgrees(JsonElement report, decimal balance)
    {
        Assert.Equal(balance, SalesHarness.Amount(report.GetProperty("totals").GetProperty("total")));
        var reconciliation = report.GetProperty("reconciliation");
        Assert.Equal(balance, SalesHarness.Amount(reconciliation.GetProperty("subLedger")));
        Assert.Equal(balance, SalesHarness.Amount(reconciliation.GetProperty("ledger")));
        Assert.Equal(0, reconciliation.GetProperty("unresolvedFailures").GetInt32());
    }

    private async Task AssertBookedAsync(string sourceType, Guid source, params (string Account, decimal Balance)[] lines) =>
        Assert.Equal(
            lines.OrderBy(line => line.Account, StringComparer.Ordinal).Select(line => $"{line.Account}={line.Balance.ToString("0.00", CultureInfo.InvariantCulture)}"),
            await StringsAsync(
                $"""
                 SELECT l.account_code || '=' || round(l.debit - l.credit, 2)::text
                   FROM ledger.journal_lines l JOIN ledger.journal_entries e ON e.id = l.entry_id
                  WHERE e.tenant_id = '{_sales.Tenant.Value}' AND e.source_type = '{sourceType}' AND e.source_event_id = '{source}'
                  ORDER BY l.account_code
                 """));

    private static Guid Id(JsonElement element) => element.GetProperty("id").GetGuid();

    private static string? Text(JsonElement element, string name) => element.TryGetProperty(name, out var value) ? value.GetString() : null;

    private async Task OwnerAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(1, await TestDatabase.ExecuteAsync(owner, sql, Ct));
    }

    private async Task<long> CountAsync(string table, string where)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM {table} WHERE tenant_id = '{_sales.Tenant.Value}' AND {where}", Ct);
    }

    private async Task<List<string>> StringsAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.StringsAsync(owner, sql, Ct);
    }
}
