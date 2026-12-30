using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Payments;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;
using ErpCore.Infrastructure.Tenancy;
using Microsoft.Extensions.DependencyInjection;
using Wolverine.Tracking;
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;
using static ErpCore.IntegrationTests.Payments.RefundCompany;
using static ErpCore.IntegrationTests.Sales.CounterSaleCompany;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>The counter sale (ERPCO-512): an invoice for a shop's retail buyer is posted together with its whole payment, or not at all.</summary>
public sealed class CounterSaleTests(PostgresFixture postgres, CounterSaleHost host)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<CounterSaleHost>
{
    private static readonly string[] TillRoles = ["Cashier", "Shop expenses"];

    private CounterSaleCompany _company = null!;

    private SalesHarness Sales => _company.Sales;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _company = await CounterSaleCompany.OpenAsync(host, "counter-sale");
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task Post_and_pay_leaves_a_posted_invoice_that_owes_nothing()
    {
        var invoice = await _company.DraftAsync(date: Sales.TodayPlus(-1));

        var session = await Sales.TrackedAsync(async () => await OkAsync(_company.PayAndPostAsync(invoice, "100.00")));

        Assert.Equal("posted", Text(await _company.InvoiceAsync(invoice), "status"));
        await _company.AssertOwedAsync(invoice, "100.00", "0.00");
        var payment = Assert.Single(await _company.PaymentsAsync(invoice));

        // Without a date the money came in today, which in Baku is already the day after the UTC date.
        Assert.Equal(("cash", "100.00", Sales.Today), (Text(payment, "method"), Text(payment, "amount"), Text(payment, "paymentDate")));
        Assert.Equal(_company.Shop, payment.GetProperty("warehouseId").GetGuid());
        Assert.Equal(Id(payment), Assert.Single(session.Executed.MessagesOf<PaymentRecorded>()).PaymentId);
        Assert.Equal(1, await _company.CountAsync("ledger.journal_entries", $"source_event_id = '{Id(payment)}'"));
        Assert.Equal(96m, await Sales.StockAsync(_company.Shop, _company.Product));
    }

    [Fact]
    public async Task Without_a_payment_it_is_not_posted()
    {
        var invoice = await _company.DraftAsync();

        await RefusedAsync(Sales.PostAsync(invoice), HttpStatusCode.Conflict, "sales.retail_buyer_full_payment_required");
        await SaysAsync(Sales.PostAsync(invoice), ("customerName", BuyerName));

        await _company.AssertUntouchedAsync(invoice);
    }

    [Fact]
    public async Task A_payment_that_fails_after_its_row_leaves_nothing_behind()
    {
        var invoice = await _company.DraftAsync();
        host.PaymentFails = true;

        var session = await Sales.TrackedAsync(
            () => RefusedAsync(_company.PayAndPostAsync(invoice, "100.00"), HttpStatusCode.BadRequest, "payments.exceeds_outstanding"));

        await _company.AssertUntouchedAsync(invoice);
        Assert.Empty(session.Executed.MessagesOf<PaymentRecorded>());
        Assert.Equal(0, await _company.CountAsync("audit.entries", "entity_type = 'Payment'"));
        Assert.Equal(0, await _company.CountAsync("ledger.journal_entries", "source_type LIKE 'payments.%'"));

        // The number was not used up: the next sale is the company's first invoice.
        host.PaymentFails = false;
        await _company.SoldAsync(invoice, "100.00");
        Assert.Matches("(^|[^0-9])0*1$", Text(await _company.InvoiceAsync(invoice), "number")!);
    }

    [Fact]
    public async Task Too_little_stock_leaves_no_payment_and_no_number()
    {
        var tooMany = await _company.DraftAsync(quantity: 101m);

        await RefusedAsync(_company.PayAndPostAsync(tooMany, "2525.00"), HttpStatusCode.Conflict, "inventory.insufficient_stock");

        await _company.AssertUntouchedAsync(tooMany);
        var next = await _company.DraftAsync();
        await _company.SoldAsync(next, "100.00");
        Assert.Matches("(^|[^0-9])0*1$", Text(await _company.InvoiceAsync(next), "number")!);
    }

    [Fact]
    public async Task A_member_of_another_shop_does_not_find_the_invoice()
    {
        var invoice = await _company.DraftAsync();
        var seller = await MemberAsync(host.Harness, Sales.Client, "Sales");
        await RestrictAsync(host.Harness, seller.Email, await WarehouseAsync(Sales.Client));

        await RefusedAsync(
            _company.PayAndPostAsync(invoice, "100.00", browser: seller.Browser), HttpStatusCode.NotFound, "sales.invoice_not_found");

        await _company.AssertUntouchedAsync(invoice);
    }

    /// <summary>ERPCO-760: the ready role for the cashier is enough for every step of the guide "Kassirin bir günü", for a member
    /// limited to the own shop: a sale for cash, a sale on debt to a customer added on the spot and a return with the money back.
    /// An expense from the till needs the second ready role, "Shop expenses" (decision 193). It dates nothing back and undoes no
    /// payment.</summary>
    [Fact]
    public async Task The_cashier_role_is_enough_for_a_day_at_the_counter()
    {
        await Sales.MapExpensesAsync();
        await Sales.OpenForShopsAsync("utilities");
        // A cashier sells at the list's price (GH #841).
        var lists = await Sales.Client.GetFromJsonAsync<JsonElement>("/api/catalog/price-lists", Ct);
        var standard = Id(lists.EnumerateArray().Single(list => list.GetProperty("isDefault").GetBoolean()));
        await OkAsync(Sales.PutJsonAsync(
            $"/api/catalog/price-lists/{standard}/items", new { productId = _company.Product, unitPrice = "25", validFrom = Sales.Today }));
        var cashier = await MemberAsync(host.Harness, Sales.Client, "Cashier");
        await RestrictAsync(host.Harness, cashier.Email, _company.Shop);
        var browser = cashier.Browser;

        Task<HttpResponseMessage> Send(string path, object body) => BffHarness.PostJsonAsync(
            browser, path, body, new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") });

        async Task<Guid> Made(string path, object body)
        {
            var response = await Send(path, body);
            Assert.True(response.StatusCode == HttpStatusCode.Created, $"{path}: {await response.Content.ReadAsStringAsync(Ct)}");
            return Id(await response.Content.ReadFromJsonAsync<JsonElement>(Ct));
        }

        object Draft(Guid customer, string date) => new
        {
            customerId = customer,
            issueDate = date,
            warehouseId = _company.Shop,
            lines = new[] { new { productId = _company.Product, quantity = "4", unitPrice = "25", discountPercent = "0" } },
        };

        foreach (var path in new[]
        {
            "/api/inventory/warehouses", $"/api/inventory/stock?productId={_company.Product}&warehouseId={_company.Shop}", "/api/parties/retail-buyers", "/api/metadata/records/customer",
            "/api/metadata/records/product", "/api/metadata/entities/product/schema", "/api/sales/price-lists",
            "/api/sales/vat-status", "/api/sales/invoices", "/api/payments/payments",
        })
        {
            var read = await browser.GetAsync(path, Ct);
            Assert.True(read.StatusCode == HttpStatusCode.OK, $"{path}: {(int)read.StatusCode} {await read.Content.ReadAsStringAsync(Ct)}");
        }

        // A sale for cash to the shop's retail buyer.
        var sale = await Made("/api/sales/invoices", Draft(_company.Buyer, Sales.Today));
        await Sales.TrackedAsync(async () => await OkAsync(_company.PayAndPostAsync(sale, "100.00", browser: browser)));

        // A sale on debt to a customer who was not in the list, and the money when it is brought.
        var customer = await Made(
            "/api/metadata/records/customer", new { data = new { name = "New buyer", kind = "legal", country = "AZ" } });
        var debt = await Made("/api/sales/invoices", Draft(customer, Sales.Today));
        await Sales.TrackedAsync(async () => await OkAsync(Send($"/api/sales/invoices/{debt}/post", new { })));
        await Sales.TrackedAsync(async () => await Made(
            "/api/payments/payments", new { invoiceId = debt, amount = "100.00", method = "cash", paymentDate = Sales.Today }));
        await _company.AssertOwedAsync(debt, "100.00", "0.00");

        // One piece comes back and its money is given back.
        var line = (await _company.InvoiceAsync(sale)).GetProperty("lines")[0].GetProperty("id").GetGuid();
        var credit = await Made(
            $"/api/sales/invoices/{sale}/credit-notes",
            new { issueDate = Sales.Today, lines = new[] { new { invoiceLineId = line, quantity = "1" } } });
        await Sales.TrackedAsync(async () => await OkAsync(Send($"/api/sales/invoices/{credit}/post", new { })));
        await Sales.TrackedAsync(async () => await Made(
            "/api/payments/refunds", new { invoiceId = sale, amount = "25.00", method = "cash" }));

        // An expense from the till: not the cashier's until the administrator ticks the second role.
        var expense = new { category = "utilities", amount = "5.00" };
        Assert.Equal(HttpStatusCode.Forbidden, (await Send("/api/payments/shop-expenses", expense)).StatusCode);
        var members = await Sales.Client.GetFromJsonAsync<JsonElement>("/api/identity/members", Ct);
        var membership = members.EnumerateArray().Single(member => member.GetProperty("email").GetString() == cashier.Email).GetProperty("membershipId").GetGuid();
        var given = await Sales.PutJsonAsync($"/api/identity/members/{membership}/roles", new { roles = TillRoles });
        Assert.True(given.StatusCode == HttpStatusCode.NoContent, await given.Content.ReadAsStringAsync(Ct));
        foreach (var path in new[] { "/api/payments/shop-expenses", "/api/payments/shop-expenses/articles" })
        {
            Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(path, Ct)).StatusCode);
        }

        await Made("/api/payments/shop-expenses", expense);

        // Not another day, and no undoing of a payment.
        await RefusedAsync(
            Send("/api/sales/invoices", Draft(_company.Buyer, Sales.TodayPlus(-1))), HttpStatusCode.Conflict, "sales.date_not_today");
        var payment = (await _company.PaymentsAsync(debt))[0];
        var reversed = await Send($"/api/payments/payments/{Id(payment)}/reverse", new { date = Sales.Today, reason = "Typed twice" });
        Assert.Equal(HttpStatusCode.Forbidden, reversed.StatusCode);
    }

    [Theory]
    [InlineData("99.99")]
    [InlineData("100.01")]
    public async Task Another_amount_is_refused_and_says_what_is_left(string amount)
    {
        var invoice = await _company.DraftAsync();

        await AssertLeftAsync(_company.PayAndPostAsync(invoice, amount), "100.00");

        await _company.AssertUntouchedAsync(invoice);
    }

    [Fact]
    public async Task The_same_key_sent_twice_pays_once()
    {
        var invoice = await _company.DraftAsync();

        var first = await _company.PayAndPostAsync(invoice, "100.00", key: "counter-1");
        var repeat = await _company.PayAndPostAsync(invoice, "100.00", key: "counter-1");

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (first.StatusCode, repeat.StatusCode));
        Assert.Equal("true", Assert.Single(repeat.Headers.GetValues("Idempotent-Replay")));
        Assert.Single(await _company.PaymentsAsync(invoice));
    }

    [Fact]
    public async Task Two_at_once_take_one_payment()
    {
        var invoice = await _company.DraftAsync();

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(host.Harness.OwnerConnectionString, Ct);
        await using var held = await owner.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(owner, $"SELECT 1 FROM sales.invoices WHERE id = '{invoice}' FOR UPDATE", Ct);

        // Both are let go only when both wait for the row, so each has done all it does before the lock.
        var both = Task.WhenAll(_company.PayAndPostAsync(invoice, "100.00"), _company.PayAndPostAsync(invoice, "100.00"));
        await RowAwaitedAsync(2);
        await held.RollbackAsync(Ct);
        var answers = await both;

        Assert.Single(answers, answer => answer.StatusCode == HttpStatusCode.OK);
        var second = Assert.Single(answers, answer => answer.StatusCode != HttpStatusCode.OK);
        await RefusedAsync(Task.FromResult(second), HttpStatusCode.Conflict, "sales.payment_not_allowed_on_posted");
        Assert.Single(await _company.PaymentsAsync(invoice));
    }

    [Fact]
    public async Task It_needs_the_right_to_post_and_the_right_to_take_money()
    {
        var invoice = await _company.DraftAsync();
        var poster = await MemberAsync(host.Harness, Sales.Client, "Warehouse");
        await GrantAsync(host.Harness, Sales.Client, poster.Email, ["sales.read", "sales.post"]);
        var cashier = await MemberAsync(host.Harness, Sales.Client, "Warehouse");
        await GrantAsync(host.Harness, Sales.Client, cashier.Email, ["sales.read", "payments.write"]);
        var both = await MemberAsync(host.Harness, Sales.Client, "Warehouse");
        await GrantAsync(host.Harness, Sales.Client, both.Email, ["sales.read", "sales.post", "payments.write"]);
        var seller = await MemberAsync(host.Harness, Sales.Client, "Sales");

        await RefusedAsync(
            _company.PayAndPostAsync(invoice, "100.00", browser: poster.Browser), HttpStatusCode.Forbidden, "sales.payment_right_required");
        Assert.Equal(HttpStatusCode.Forbidden, (await _company.PayAndPostAsync(invoice, "100.00", browser: cashier.Browser)).StatusCode);

        // Who may not read payments is not told what is left to pay.
        await AssertLeftAsync(_company.PayAndPostAsync(invoice, "1.00", browser: both.Browser), null);
        await _company.AssertUntouchedAsync(invoice);

        await OkAsync(_company.PayAndPostAsync(invoice, "100.00", browser: seller.Browser));
        await _company.AssertOwedAsync(invoice, "100.00", "0.00");
    }

    [Fact]
    public async Task Only_a_draft_invoice_of_a_retail_buyer_takes_a_payment()
    {
        var named = await _company.DraftAsync(customer: _company.Customer);
        await RefusedAsync(_company.PayAndPostAsync(named, "100.00"), HttpStatusCode.BadRequest, "sales.payment_not_allowed_for_customer");
        await SaysAsync(_company.PayAndPostAsync(named, "100.00"), ("customerName", "Acme Sp. z o.o."));
        await OkAsync(_company.PostAsync(named, new { }));
        await _company.AssertOwedAsync(named, "0.00", "100.00");

        var retail = await _company.DraftAsync();
        var posted = await OkAsync(_company.PayAndPostAsync(retail, "100.00"));
        await RefusedAsync(_company.PayAndPostAsync(retail, "100.00"), HttpStatusCode.Conflict, "sales.payment_not_allowed_on_posted");
        await SaysAsync(_company.PayAndPostAsync(retail, "100.00"), ("number", Text(posted, "number")!));
        await RefusedAsync(_company.PostAsync(retail, new { }), HttpStatusCode.Conflict, "sales.invoice_posted");

        var note = Id(await CreatedAsync(Sales.PostJsonAsync(
            $"/api/sales/invoices/{retail}/credit-notes",
            new { issueDate = Sales.Today, lines = new[] { new { invoiceLineId = Id(posted.GetProperty("lines")[0]), quantity = "1" } } })));
        await RefusedAsync(_company.PayAndPostAsync(note, "25.00"), HttpStatusCode.BadRequest, "sales.payment_not_allowed_for_customer");
        await OkAsync(_company.PostAsync(note, new { }));
        Assert.Single(await _company.PaymentsAsync(retail));
    }

    [Fact]
    public async Task An_invoice_worth_nothing_is_posted_without_a_payment()
    {
        var invoice = await _company.DraftAsync(price: 0m);

        await RefusedAsync(_company.PayAndPostAsync(invoice, "1.00"), HttpStatusCode.Conflict, "sales.retail_nothing_to_pay");
        await OkAsync(_company.PostAsync(invoice, new { }));

        Assert.Equal(0, await _company.CountAsync("payments.payments"));
    }

    [Fact]
    public async Task The_method_the_amount_and_the_date_are_checked()
    {
        var invoice = await _company.DraftAsync(date: Sales.TodayPlus(-2));

        await RefusedAsync(_company.PayAndPostAsync(invoice, "100.00", "shells"), HttpStatusCode.BadRequest, "payments.method_invalid");
        await RefusedAsync(
            _company.PayAndPostAsync(invoice, "100.00", date: Sales.TodayPlus(-3)), HttpStatusCode.BadRequest, "sales.retail_payment_date_invalid");
        await RefusedAsync(
            _company.PayAndPostAsync(invoice, "100.00", date: Sales.TodayPlus(1)), HttpStatusCode.BadRequest, "sales.retail_payment_date_invalid");
        await SaysAsync(
            _company.PayAndPostAsync(invoice, "100.00", date: Sales.TodayPlus(1)), ("from", Sales.TodayPlus(-2)), ("to", Sales.Today));
        Assert.Equal(HttpStatusCode.BadRequest, (await _company.PayAndPostAsync(invoice, "much")).StatusCode);
        await RefusedAsync(_company.PayAndPostAsync(invoice, "100.001"), HttpStatusCode.BadRequest, "sales.amount_format");
        await SaysAsync(
            _company.PayAndPostAsync(invoice, "100.001"),
            ("title", "The payment amount is 100.001, with more than two decimals. Enter it with at most two."));
        Assert.Equal(HttpStatusCode.BadRequest, (await _company.PayAndPostAsync(invoice, "100.00", date: "yesterday")).StatusCode);
        await _company.AssertUntouchedAsync(invoice);

        await _company.SoldAsync(invoice, "100.00", "card", Sales.TodayPlus(-1));
        var payment = Assert.Single(await _company.PaymentsAsync(invoice));
        Assert.Equal(("card", Sales.TodayPlus(-1)), (Text(payment, "method"), Text(payment, "paymentDate")));
    }

    [Fact]
    public async Task A_wrong_date_and_a_wrong_amount_are_told_in_one_answer()
    {
        var invoice = await _company.DraftAsync();
        var member = await MemberAsync(host.Harness, Sales.Client, "Warehouse");
        await GrantAsync(host.Harness, Sales.Client, member.Email, ["sales.read", "sales.post", "payments.write"]);

        // Who may not read payments is told of the date alone, whether the amount is right or wrong: no trying out what is left.
        string[] both = ["/payment/amount", "/payment/date"], date = ["/payment/date"];
        foreach (var (browser, amount, toPay, fields) in new[]
        {
            (Sales.Client, "99.00", "100.00", both),
            (member.Browser, "99.00", null, date),
            (member.Browser, "100.00", null, date),
        })
        {
            using var refused = await _company.PayAndPostAsync(invoice, amount, date: Sales.TodayPlus(1), browser: browser);
            var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal(
                (HttpStatusCode.BadRequest, "sales.retail_payment_date_invalid", Sales.Today, toPay),
                (refused.StatusCode, Text(problem, "code"), Text(problem, "to"), Text(problem, "toPay")));
            Assert.Equal(fields, FieldsOf(problem));
            var dated = $"The payment on the invoice for {BuyerName} is dated {Sales.TodayPlus(1)}. Choose a day from the invoice's date ({Sales.Today}) to today ({Sales.Today}).";
            Assert.Equal(
                fields == both
                    ? $"{dated} The payment is 99.00, which is not the whole amount left to pay on the invoice for {BuyerName}. Reload it and check the amount."
                    : dated,
                Text(problem, "title"));
        }

        using var unreadable = await _company.PayAndPostAsync(invoice, "much", "shells", "yesterday");
        Assert.Equal(["/payment/amount", "/payment/date", "/payment/method"], FieldsOf(await unreadable.Content.ReadFromJsonAsync<JsonElement>(Ct)));
        await _company.AssertUntouchedAsync(invoice);
    }

    [Fact]
    public async Task An_unknown_method_does_not_tell_whether_the_amount_was_right()
    {
        var invoice = await _company.DraftAsync();
        var member = await MemberAsync(host.Harness, Sales.Client, "Warehouse");
        await GrantAsync(host.Harness, Sales.Client, member.Email, ["sales.read", "sales.post", "payments.write"]);

        // Each pair is a wrong amount and the right one: the two answers are the same to the last word.
        foreach (var method in new[] { "shells", "" })
        {
            var told = new List<string>();
            foreach (var amount in new[] { "99.00", "100.00" })
            {
                using var refused = await _company.PayAndPostAsync(invoice, amount, method, browser: member.Browser);
                var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
                Assert.Equal((HttpStatusCode.BadRequest, "payments.method_invalid"), (refused.StatusCode, Text(problem, "code")));
                told.Add(string.Join('\n', problem.EnumerateObject().Where(part => part.Name != "traceId").Select(part => part.ToString())));
            }

            Assert.Equal(told[0], told[1]);
        }

        await _company.AssertUntouchedAsync(invoice);
    }

    [Fact]
    public async Task An_invoice_moved_to_another_shop_while_its_post_waits_is_not_found()
    {
        var other = await Sales.CreateWarehouseAsync("SECOND");
        var invoice = await _company.DraftAsync();
        var seller = await MemberAsync(host.Harness, Sales.Client, "Sales");
        await RestrictAsync(host.Harness, seller.Email, _company.Shop);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(host.Harness.OwnerConnectionString, Ct);
        await using var held = await owner.BeginTransactionAsync(Ct);
        Assert.Equal(1, await TestDatabase.ExecuteAsync(owner, $"UPDATE sales.invoices SET warehouse_id = '{other}' WHERE id = '{invoice}'", Ct));

        var posted = _company.PayAndPostAsync(invoice, "100.00", browser: seller.Browser);
        await RowAwaitedAsync(1);
        await held.CommitAsync(Ct);

        await RefusedAsync(posted, HttpStatusCode.NotFound, "sales.invoice_not_found");
        await _company.AssertUntouchedAsync(invoice);
    }

    [Fact]
    public async Task A_retail_buyer_buys_only_in_its_own_shop_and_only_while_offered()
    {
        var other = await Sales.CreateWarehouseAsync("SECOND");
        await Sales.TrackedAsync(() => Sales.ReceiveAsync(other, _company.Product, 10m, 10m));
        var elsewhere = await _company.DraftAsync(shop: other);
        await RefusedAsync(_company.PayAndPostAsync(elsewhere, "100.00"), HttpStatusCode.Conflict, "sales.retail_buyer_other_shop");
        await RefusedAsync(Sales.PostAsync(elsewhere), HttpStatusCode.Conflict, "sales.retail_buyer_other_shop");
        await SaysAsync(
            Sales.PostAsync(elsewhere), ("customerName", BuyerName), ("warehouseName", "Warehouse SECOND"));

        var invoice = await _company.DraftAsync();
        await _company.OfferAsync(_company.Shop, false);
        await RefusedAsync(_company.PayAndPostAsync(invoice, "100.00"), HttpStatusCode.Conflict, "sales.retail_buyer_not_offered");

        await NotOfferedAsync(invoice, buyer: false, shop: true);
        await SaysAsync(
            Sales.PostAsync(invoice),
            ("customerName", BuyerName),
            ("title", $"{BuyerName} is switched off. Choose a named customer, or ask an administrator to turn it on."));

        await _company.OfferAsync(_company.Shop, true);
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(host.Harness.OwnerConnectionString, Ct))
        {
            Assert.Equal(1, await TestDatabase.ExecuteAsync(owner, $"UPDATE inventory.warehouses SET is_active = false WHERE id = '{_company.Shop}'", Ct));
        }

        await RefusedAsync(_company.PayAndPostAsync(invoice, "100.00"), HttpStatusCode.Conflict, "sales.retail_buyer_not_offered");
        await NotOfferedAsync(invoice, buyer: true, shop: false);
        await SaysAsync(
            Sales.PostAsync(invoice),
            ("customerName", BuyerName),
            ("title", $"The warehouse of {BuyerName} is not in use any more. Ask an administrator to turn it on, or choose another warehouse."));
        await _company.AssertUntouchedAsync(invoice);
    }

    [Fact]
    public async Task After_an_undo_the_payment_route_takes_the_whole_debt_or_nothing()
    {
        var invoice = await _company.DraftAsync();
        await OkAsync(_company.PayAndPostAsync(invoice, "100.00"));
        await CreatedAsync(_company.UndoAsync(Id(Assert.Single(await _company.PaymentsAsync(invoice)))));

        await RefusedAsync(_company.PayAsync(invoice, "40.00"), HttpStatusCode.Conflict, "payments.retail_buyer_full_amount_required");
        await SaysAsync(
            _company.PayAsync(invoice, "40.00"), ("owed", "100.00"), ("number", Text(await _company.InvoiceAsync(invoice), "number")!));
        await RefusedAsync(_company.PayAsync(invoice, "100.01"), HttpStatusCode.Conflict, "payments.exceeds_outstanding");
        await CreatedAsync(_company.PayAsync(invoice, "100.00"));

        var named = await _company.DraftAsync(customer: _company.Customer);
        await OkAsync(_company.PostAsync(named, new { }));
        await CreatedAsync(_company.PayAsync(named, "40.00"));
    }

    [Fact]
    public async Task Money_is_not_taken_before_the_companys_start_date()
    {
        var start = Day(Sales.Today);
        await Sales.StartedAsync(start);
        var invoice = await _company.DraftAsync(date: Sales.TodayPlus(-1));

        await RefusedAsync(
            _company.PayAndPostAsync(invoice, "100.00", "bank", Sales.TodayPlus(-1)), HttpStatusCode.BadRequest, "payments.before_start_date");
        await _company.AssertUntouchedAsync(invoice);

        await OkAsync(_company.PayAndPostAsync(invoice, "100.00", "bank", Sales.Today));
    }

    [Fact]
    public async Task Cash_is_not_taken_before_the_day_its_till_starts()
    {
        // The company started earlier: only the shop's own till can refuse the day.
        await Sales.StartedAsync(Day(Sales.TodayPlus(-5)));
        await Sales.OpenedAsync("5.00", shop: _company.Shop, date: Day(Sales.Today));
        var invoice = await _company.DraftAsync(date: Sales.TodayPlus(-1));

        await RefusedAsync(
            _company.PayAndPostAsync(invoice, "100.00", "cash", Sales.TodayPlus(-1)), HttpStatusCode.BadRequest, "payments.before_start_date");
        await _company.AssertUntouchedAsync(invoice);

        await OkAsync(_company.PayAndPostAsync(invoice, "100.00", "cash", Sales.Today));
        Assert.Equal(_company.Shop, Assert.Single(await _company.PaymentsAsync(invoice)).GetProperty("warehouseId").GetGuid());
    }

    [Theory]
    [InlineData("start", "payments.before_start_date")]
    [InlineData("closed", "period_closed")]
    public async Task The_payment_alone_waits_for_the_companys_dates_and_is_judged_by_the_new_ones(string date, string code)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(host.Harness.OwnerConnectionString, Ct);
        await using var held = await owner.BeginTransactionAsync(Ct);
        await HoldCompanyAsync(owner);

        var recorded = RecordAloneAsync(Day(Sales.TodayPlus(-1)));
        await Assert.ThrowsAsync<TimeoutException>(() => recorded.WaitAsync(TimeSpan.FromSeconds(2), Ct));

        Assert.Equal(1, await TestDatabase.ExecuteAsync(
            owner,
            date == "start"
                ? $"INSERT INTO payments.money_starts (id, tenant_id, start_date, set_at, set_by) VALUES (gen_random_uuid(), '{Sales.Tenant.Value}', '{Sales.Today}', now(), gen_random_uuid())"
                : $"UPDATE identity.tenants SET closed_until = '{Sales.TodayPlus(-1)}' WHERE id = '{Sales.Tenant.Value}'",
            Ct));
        await held.CommitAsync(Ct);

        Assert.EndsWith(code, await recorded.WaitAsync(TestTimeouts.Default, Ct), StringComparison.Ordinal);
        Assert.Equal(0, await _company.CountAsync("payments.payments"));
    }

    [Fact]
    public async Task A_posting_that_waits_for_the_companys_dates_holds_no_document()
    {
        var invoice = await _company.DraftAsync();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(host.Harness.OwnerConnectionString, Ct);
        await using var held = await owner.BeginTransactionAsync(Ct);
        await HoldCompanyAsync(owner);

        var posted = _company.PayAndPostAsync(invoice, "100.00");
        await Assert.ThrowsAsync<TimeoutException>(() => posted.WaitAsync(TimeSpan.FromSeconds(2), Ct));

        // Fails at once if the waiting request has the row.
        await using (var other = await TestDatabase.OpenOwnerConnectionAsync(host.Harness.OwnerConnectionString, Ct))
        {
            await TestDatabase.ExecuteAsync(other, $"SELECT 1 FROM sales.invoices WHERE id = '{invoice}' FOR UPDATE NOWAIT", Ct);
        }

        await held.RollbackAsync(Ct);
        await OkAsync(posted);
    }

    /// <summary>The name CounterSaleCompany's shop gives its retail buyer.</summary>
    private const string BuyerName = "Pərakəndə alıcı, Warehouse MAIN";

    /// <summary>The refusal carries what a screen needs to say what is wrong (decision 174).</summary>
    private static async Task SaysAsync(Task<HttpResponseMessage> call, params (string Name, string Value)[] facts)
    {
        using var refused = await call;
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(facts, facts.Select(fact => (fact.Name, Text(problem, fact.Name)!)));
    }

    /// <summary>The refusal names the buyer and its shop, and says which of the two is out of use.</summary>
    private async Task NotOfferedAsync(Guid invoice, bool buyer, bool shop)
    {
        using var refused = await Sales.PostAsync(invoice);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal((BuyerName, "Warehouse MAIN"), (Text(problem, "customerName"), Text(problem, "warehouseName")));
        Assert.Equal(
            (buyer, shop), (problem.GetProperty("customerInUse").GetBoolean(), problem.GetProperty("warehouseInUse").GetBoolean()));
    }

    private static IEnumerable<string> FieldsOf(JsonElement problem) =>
        problem.GetProperty("errors").EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal);

    /// <summary>Waits until this many postings stand before the held invoice row.</summary>
    private async Task RowAwaitedAsync(int postings)
    {
        await using var watcher = await TestDatabase.OpenOwnerConnectionAsync(host.Harness.OwnerConnectionString, Ct);
        await Eventually.UntilAsync(
            ct => TestDatabase.CountAsync(
                watcher,
                "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock' "
                    + "AND query LIKE '%sales.invoices%FOR UPDATE%'",
                ct),
            waiting => waiting == postings,
            "the postings waiting for the invoice row",
            Ct,
            TestTimeouts.Scaled(TimeSpan.FromSeconds(15)));
    }

    private Task<int> HoldCompanyAsync(Npgsql.NpgsqlConnection connection) =>
        TestDatabase.ExecuteAsync(connection, $"SELECT 1 FROM identity.tenants WHERE id = '{Sales.Tenant.Value}' FOR UPDATE", Ct);

    /// <summary>The payment as Sales asks for it, without Sales: the code of its refusal, or null.</summary>
    private async Task<string?> RecordAloneAsync(DateOnly date)
    {
        await using var scope = host.Harness.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TenantContext>();
        context.Current = Sales.Tenant;
        context.UserId = Guid.CreateVersion7();
        await using var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, Sales.Tenant, Ct, context.UserId);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        var payment = new InvoicePayment(
            Guid.CreateVersion7(), new Money(100m, new Currency("AZN")), _company.Shop, "bank", 100m, date, Guid.CreateVersion7(), "Cashier");
        var recorded = await scope.ServiceProvider.GetRequiredService<IPaymentRecording>().RecordAsync(payment, transaction, Ct);
        await transaction.CommitAsync(Ct);
        return recorded.Error?.Code;
    }

    private static DateOnly Day(string date) => DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture);
}
