using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Sales.Contracts;
using static ErpCore.IntegrationTests.Payments.CustomerOpeningDebtTests;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>What a customer owes in all, over shops and debts from before the program, and one payment of it (ERPCO-802).</summary>
public sealed class CustomerDebtTests(PostgresFixture postgres, RefundHost host) : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private const string Payments = "/api/payments/payments";

    private const string Name = "Acme Sp. z o.o.";

    private const string TooMuch = "payments.exceeds_customer_debt";

    private static readonly DateOnly Start = Today.AddDays(-9);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await host.EnsureStartedAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task The_debt_is_added_up_and_paid_oldest_first()
    {
        await using var shop = await OpenAsync("debt-oldest");
        // Drafted the later one first, so only the document date, not the order of the ids, can put the earlier one first.
        var laterDraft = await shop.DraftAsync(shop.Own, "30.00", -5);
        var earlierDraft = await shop.DraftAsync(shop.Own, "50.00", -8);
        var earlier = await shop.PostAsync(earlierDraft, "50.00");
        var later = await shop.PostAsync(laterDraft, "30.00");
        var old = await shop.OldDebtAsync("KB-1", "20.00");

        var owes = await shop.DebtAsync();
        Assert.Equal(("100.00", "100.00", false, "AZN", Name), Sums(owes));
        Assert.Equal(
            [$"opening_debt {old} KB-1 20.00", Row(earlier, "50.00"), Row(later, "30.00")],
            Rows(owes));

        var paid = await shop.PaidAsync("60.00");

        Assert.Equal(
            ("60.00", "cash", shop.Sales.Today, shop.Own),
            (Field(paid, "amount"), Field(paid, "method"), Field(paid, "paymentDate"), paid.GetProperty("warehouseId").GetGuid()));
        Assert.Equal(
            [$"opening_debt {old} KB-1 20.00", $"invoice {earlier.Id} {earlier.Number} 40.00"],
            paid.GetProperty("rows").EnumerateArray()
                .Select(row => $"{Field(row, "kind")} {row.GetProperty("documentId").GetGuid()} {Field(row, "number")} {Field(row, "amount")}"));
        Assert.Equal([Row(earlier, "10.00"), Row(later, "30.00")], Rows(await shop.DebtAsync()));
        Assert.Equal("60.00", await shop.TillAsync(shop.Own));
        await shop.AssertBookedAsync();

        // Each part is an ordinary payment of its document: taken back, the document owes it again.
        var part = paid.GetProperty("rows")[1].GetProperty("id").GetGuid();
        await shop.Sales.TrackedAsync(() => CreatedAsync(BffHarness.PostJsonAsync(
            shop.Sales.Client, $"{Payments}/{part}/reverse", new { date = shop.Sales.Today, reason = "Typed wrong" }, Key())));
        Assert.Equal([Row(earlier, "50.00"), Row(later, "30.00")], Rows(await shop.DebtAsync()));

        var wired = await shop.PaidAsync("80.00", "bank");

        // A bank row keeps its invoice's shop, so that shop's day totals count it.
        var kept = (await shop.PaymentsAsync()).ToDictionary(row => row.GetProperty("id").GetGuid(), row => Field(row, "warehouseId"));
        Assert.Equal(
            [shop.Own.ToString(), shop.Own.ToString()],
            wired.GetProperty("rows").EnumerateArray().Select(row => kept[row.GetProperty("id").GetGuid()]));
        var nothing = await shop.DebtAsync();
        Assert.Equal(("0.00", "0.00"), (Field(nothing, "total"), Field(nothing, "here")));
        Assert.Empty(Rows(nothing));
        Assert.Equal("20.00", await shop.TillAsync(shop.Own));
        await shop.AssertBookedAsync();
    }

    [Fact]
    public async Task A_credit_note_and_an_earlier_payment_come_off_and_an_overpaid_invoice_is_not_taken_off_the_others()
    {
        await using var shop = await OpenAsync("debt-off");
        var returned = await shop.InvoiceAsync(shop.Own, "40.00", -8);
        var part = await shop.InvoiceAsync(shop.Own, "30.00", -7);
        var full = await shop.InvoiceAsync(shop.Own, "20.00", -6);
        var open = await shop.InvoiceAsync(shop.Own, "10.00", -5);
        await shop.InvoicePaidAsync(returned, "40.00");
        await shop.ReturnAsync(returned);
        await shop.InvoicePaidAsync(part, "12.00");
        await shop.InvoicePaidAsync(full, "20.00");

        var owes = await shop.DebtAsync();

        // The returned invoice is overpaid by 40.00; the other two still owe 28.00.
        Assert.Equal(("28.00", "28.00"), (Field(owes, "total"), Field(owes, "here")));
        Assert.Equal([Row(part, "18.00"), Row(open, "10.00")], Rows(owes));
    }

    [Fact]
    public async Task The_payments_of_one_take_are_read_back_as_one_receipt()
    {
        await using var shop = await OpenAsync("debt-take");
        var earlier = await shop.InvoiceAsync(shop.Own, "50.00", -8);
        var later = await shop.InvoiceAsync(shop.Own, "30.00", -5);
        var old = await shop.OldDebtAsync("KB-1", "20.00");

        var first = Ids(await shop.PaidAsync("60.00"));
        // The host's clock stands still, and one take is told from the next by its time.
        host.Harness.Clock.Advance(TimeSpan.FromSeconds(1));
        var second = Ids(await shop.PaidAsync("15.00"));

        // Any payment of the take answers with the whole take; the later take is another paper.
        foreach (var id in first)
        {
            var take = await shop.TakeAsync(id);
            Assert.Equal(
                (Name, "60.00", "25.00", "AZN"),
                (Field(take, "customerName"), Field(take, "amount"), Field(take, "stillOwed"), Field(take, "currency")));
            Assert.Equal([$"opening_debt {old} KB-1 20.00", $"invoice {earlier.Id} {earlier.Number} 40.00"], Documents(take));
        }

        Assert.Equal(
            [$"invoice {earlier.Id} {earlier.Number} 10.00", $"invoice {later.Id} {later.Number} 5.00"],
            Documents(await shop.TakeAsync(second[0])));

        // A part taken back is off the paper and off its sum.
        await shop.Sales.TrackedAsync(() => CreatedAsync(BffHarness.PostJsonAsync(
            shop.Sales.Client, $"{Payments}/{first[1]}/reverse", new { date = shop.Sales.Today, reason = "Typed wrong" }, Key())));
        var left = await shop.TakeAsync(first[0]);
        Assert.Equal(("20.00", "65.00"), (Field(left, "amount"), Field(left, "stillOwed")));
        Assert.Equal([$"opening_debt {old} KB-1 20.00"], Documents(left));

        // A payment recorded by itself is a take of one.
        host.Harness.Clock.Advance(TimeSpan.FromSeconds(1));
        await shop.InvoicePaidAsync(later, "1.00");
        var single = (await shop.PaymentsAsync()).Single(row => Field(row, "amount") == "1.00").GetProperty("id").GetGuid();
        Assert.Equal([$"invoice {later.Id} {later.Number} 1.00"], Documents(await shop.TakeAsync(single)));

        using var unknown = await shop.Sales.Client.GetAsync($"{Payments}/{Guid.CreateVersion7()}/take", Ct);
        Assert.Equal((HttpStatusCode.NotFound, "payments.payment_not_found"), (unknown.StatusCode, await SalesHarness.CodeOf(unknown)));

        static List<Guid> Ids(JsonElement paid) => [.. paid.GetProperty("rows").EnumerateArray().Select(row => row.GetProperty("id").GetGuid())];
        static List<string> Documents(JsonElement take) => [.. take.GetProperty("documents").EnumerateArray()
            .Select(row => $"{Field(row, "kind")} {row.GetProperty("documentId").GetGuid()} {Field(row, "number")} {Field(row, "amount")}")];
    }

    [Fact]
    public async Task A_member_who_may_not_see_every_document_of_a_take_gets_no_list_of_it()
    {
        await using var shop = await OpenAsync("debt-take-scope");
        var second = await shop.WarehouseAsync("SECOND");
        var mine = await shop.InvoiceAsync(shop.Own, "30.00", -8);
        var theirs = await shop.InvoiceAsync(second, "20.00", -7);
        JsonElement paid = default;
        await shop.Sales.TrackedAsync(async () => paid = await CreatedAsync(shop.PayAsync(shop.Sales.Client, "40.00", till: shop.Own)));
        var (cashier, _) = await LimitedAsync(shop, ["payments.read"], shop.Own);
        var own = paid.GetProperty("rows")[0].GetProperty("id").GetGuid();
        var other = paid.GetProperty("rows")[1].GetProperty("id").GetGuid();

        using (var response = await cashier.GetAsync($"{Payments}/{own}/take", Ct))
        {
            var text = await response.Content.ReadAsStringAsync(Ct);
            var take = JsonSerializer.Deserialize<JsonElement>(text);
            Assert.Equal((HttpStatusCode.OK, "10.00"), (response.StatusCode, Field(take, "stillOwed")));
            Assert.Empty(take.GetProperty("documents").EnumerateArray());
            Assert.DoesNotContain(theirs.Number, text, StringComparison.Ordinal);
            Assert.DoesNotContain(mine.Id.ToString(), text, StringComparison.Ordinal);
        }

        using var refused = await cashier.GetAsync($"{Payments}/{other}/take", Ct);
        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
    }

    // An old debt is of no shop: its money is a limited member's only when it went into their till.
    [Theory]
    [InlineData("cash", true)]
    [InlineData("bank", false)]
    public async Task A_take_with_an_old_debt_is_listed_only_for_a_member_whose_till_took_it(string method, bool listed)
    {
        await using var shop = await OpenAsync($"debt-take-old-{method}");
        var mine = await shop.InvoiceAsync(shop.Own, "30.00", -8);
        await shop.OldDebtAsync("KB-7", "20.00");
        var rows = (await shop.PaidAsync("50.00", method)).GetProperty("rows").EnumerateArray().ToList();
        var (cashier, _) = await LimitedAsync(shop, ["payments.read"], shop.Own);
        Guid PaymentOf(string kind) => rows.Single(row => Field(row, "kind") == kind).GetProperty("id").GetGuid();

        using (var response = await cashier.GetAsync($"{Payments}/{PaymentOf("invoice")}/take", Ct))
        {
            var text = await response.Content.ReadAsStringAsync(Ct);
            var take = JsonSerializer.Deserialize<JsonElement>(text);
            Assert.Equal((HttpStatusCode.OK, listed ? 2 : 0), (response.StatusCode, take.GetProperty("documents").GetArrayLength()));
            Assert.Equal(listed, text.Contains("KB-7", StringComparison.Ordinal));
            Assert.Equal(listed, text.Contains(mine.Id.ToString(), StringComparison.Ordinal));
        }

        using var old = await cashier.GetAsync($"{Payments}/{PaymentOf("opening_debt")}/take", Ct);
        Assert.Equal(listed ? HttpStatusCode.OK : HttpStatusCode.NotFound, old.StatusCode);
    }

    [Fact]
    public async Task A_shops_retail_buyer_gets_no_list_and_no_sum_owed()
    {
        await using var shop = await OpenAsync("debt-take-retail");
        using var switched = await shop.Sales.PutJsonAsync($"/api/parties/retail-buyers/{shop.Own}", new { offered = true });
        shop.Customer = (await switched.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        // A walk-in buyer's invoice is posted together with its money.
        var sale = await shop.DraftAsync(shop.Own, "30.00", 0);
        await shop.Sales.TrackedAsync(async () =>
        {
            using var sold = await BffHarness.PostJsonAsync(
                shop.Sales.Client, $"/api/sales/invoices/{sale}/post", new { payment = new { method = "cash", amount = "30.00" } }, Key());
            Assert.True(sold.StatusCode == HttpStatusCode.OK, await sold.Content.ReadAsStringAsync(Ct));
        });

        var take = await shop.TakeAsync(Assert.Single(await shop.PaymentsAsync()).GetProperty("id").GetGuid());
        Assert.Empty(take.GetProperty("documents").EnumerateArray());
        Assert.Null(Field(take, "stillOwed"));
    }

    [Fact]
    public async Task What_cannot_be_taken_writes_nothing()
    {
        await using var shop = await OpenAsync("debt-refused");
        await shop.InvoiceAsync(shop.Own, "50.00", -8);
        await shop.OldDebtAsync("KB-1", "20.00");

        using (var response = await shop.PayAsync(shop.Sales.Client, "70.01"))
        {
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal(
                (HttpStatusCode.Conflict, TooMuch, Name, "70.01", "70.00", "0.00"),
                (response.StatusCode, Field(problem, "code"), Field(problem, "customer"), Field(problem, "amount"), Field(problem, "here"),
                    Field(problem, "elsewhere") ?? "0.00"));
            Assert.Equal(
                $"At most 70.00 can be taken here from {Name}; you typed 70.01. Type 70.00 or less.", Field(problem, "title"));
        }

        await RefusedAsync(shop.PayAsync(shop.Sales.Client, "0.00"), HttpStatusCode.BadRequest, "payments.amount_invalid");
        await RefusedAsync(shop.PayAsync(shop.Sales.Client, "1.00", "cheque"), HttpStatusCode.BadRequest, "payments.method_invalid");
        await RefusedAsync(
            BffHarness.PostJsonAsync(shop.Sales.Client, Company.Route(Guid.CreateVersion7()) + "/payment", new { method = "cash", amount = "1.00" }, Key()),
            HttpStatusCode.NotFound,
            "payments.customer_not_found");

        using var switched = await shop.Sales.PutJsonAsync($"/api/parties/retail-buyers/{shop.Own}", new { offered = true });
        var buyer = (await switched.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        await RefusedAsync(
            BffHarness.PostJsonAsync(shop.Sales.Client, Company.Route(buyer) + "/payment", new { method = "cash", amount = "1.00" }, Key()),
            HttpStatusCode.Conflict,
            "payments.retail_buyer_by_invoice");
        var walkIn = await shop.ReadAsync(Company.Route(buyer) + "/debt");
        Assert.Equal(("0.00", "0.00", true), (Field(walkIn, "total"), Field(walkIn, "here"), walkIn.GetProperty("retailBuyer").GetBoolean()));

        await OwnerAsync(shop, $"UPDATE identity.tenants SET closed_until = '{shop.Sales.Today}' WHERE id = '{shop.Sales.Tenant.Value}'");
        await RefusedAsync(shop.PayAsync(shop.Sales.Client, "1.00"), HttpStatusCode.BadRequest, "identity.period_closed");

        Assert.Empty(await shop.PaymentsAsync());
        Assert.Equal("70.00", Field(await shop.DebtAsync(), "total"));

        await using var other = await OpenAsync("debt-foreign");
        await RefusedAsync(
            other.Sales.Client.GetAsync(Company.Route(shop.Customer) + "/debt", Ct), HttpStatusCode.NotFound, "payments.customer_not_found");
    }

    [Fact]
    public async Task A_member_limited_to_a_shop_takes_their_shops_share_and_learns_only_the_sum_of_the_rest()
    {
        await using var shop = await OpenAsync("debt-scope");
        var second = await shop.WarehouseAsync("SECOND");
        var third = await shop.WarehouseAsync("THIRD");
        var theirs = await shop.InvoiceAsync(third, "45.00", -9);
        var mine = await shop.InvoiceAsync(shop.Own, "30.00", -8);
        var next = await shop.InvoiceAsync(second, "20.00", -7);
        var old = await shop.OldDebtAsync("KB-1", "5.00");
        var (cashier, email) = await LimitedAsync(shop, ["payments.read", "payments.write"], shop.Own);

        using (var response = await cashier.GetAsync(Company.Route(shop.Customer) + "/debt", Ct))
        {
            var text = await response.Content.ReadAsStringAsync(Ct);
            var owes = JsonSerializer.Deserialize<JsonElement>(text);
            Assert.Equal(("100.00", "35.00"), (Field(owes, "total"), Field(owes, "here")));
            Assert.Equal([$"opening_debt {old} KB-1 5.00", Row(mine, "30.00")], Rows(owes));
            foreach (var other in new[] { theirs, next })
            {
                Assert.DoesNotContain(other.Id.ToString(), text, StringComparison.Ordinal);
                Assert.DoesNotContain(other.Number, text, StringComparison.Ordinal);
            }
        }

        using (var response = await shop.PayAsync(cashier, "35.01"))
        {
            var text = await response.Content.ReadAsStringAsync(Ct);
            var problem = JsonSerializer.Deserialize<JsonElement>(text);
            Assert.Equal(
                (HttpStatusCode.Conflict, TooMuch, "35.00", "65.00"),
                (response.StatusCode, Field(problem, "code"), Field(problem, "here"), Field(problem, "elsewhere")));
            Assert.Equal(
                $"At most 35.00 can be taken here from {Name}; you typed 35.01. The other 65.00 is not taken here: it is paid in its own shop or at the office. Type 35.00 or less.",
                Field(problem, "title"));
            Assert.DoesNotContain(theirs.Number, text, StringComparison.Ordinal);
        }

        await RefusedAsync(shop.PayAsync(cashier, "1.00", "bank"), HttpStatusCode.Conflict, "payments.customer_bank_not_here");
        await RefusedAsync(shop.PayAsync(cashier, "1.00", till: third), HttpStatusCode.Forbidden, "access.out_of_scope");
        Assert.Empty(await shop.PaymentsAsync());

        // Who may write but not read payments is told only what can be taken.
        var (writer, _) = await LimitedAsync(shop, ["payments.write"], shop.Own);
        using (var response = await shop.PayAsync(writer, "35.01"))
        {
            var text = await response.Content.ReadAsStringAsync(Ct);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Null(Field(JsonSerializer.Deserialize<JsonElement>(text), "elsewhere"));
            Assert.DoesNotContain("65.00", text, StringComparison.Ordinal);
        }

        // With two shops the till is named, one of them; the money of both shops' invoices goes into it.
        var (both, _) = await LimitedAsync(shop, ["payments.read", "payments.write"], shop.Own, second);
        await RefusedAsync(shop.PayAsync(both, "1.00"), HttpStatusCode.BadRequest, "payments.till_required");
        await RefusedAsync(shop.PayAsync(both, "1.00", till: third), HttpStatusCode.Forbidden, "access.out_of_scope");

        await shop.Sales.TrackedAsync(() => CreatedAsync(shop.PayAsync(cashier, "35.00")));
        await shop.Sales.TrackedAsync(() => CreatedAsync(shop.PayAsync(both, "20.00", till: second)));

        Assert.Equal(("35.00", "20.00", "0.00"), (await shop.TillAsync(shop.Own), await shop.TillAsync(second), await shop.TillAsync(third)));
        Assert.Equal([Row(theirs, "45.00")], Rows(await shop.DebtAsync()));
        await RefusedAsync(shop.PayAsync(cashier, "1.00"), HttpStatusCode.Conflict, TooMuch);

        // A member with no limit takes every shop's, into the till they name.
        await RefusedAsync(shop.PayAsync(shop.Sales.Client, "45.00"), HttpStatusCode.BadRequest, "payments.till_required");
        await shop.Sales.TrackedAsync(() => CreatedAsync(shop.PayAsync(shop.Sales.Client, "45.00", till: shop.Own)));
        Assert.Equal("0.00", Field(await shop.DebtAsync(), "total"));
        await shop.AssertBookedAsync();
    }

    [Fact]
    public async Task Of_two_payments_of_the_debt_at_once_only_what_is_left_is_taken()
    {
        await using var shop = await OpenAsync("debt-race");
        var invoice = await shop.InvoiceAsync(shop.Own, "50.00", -8);
        await shop.InvoiceAsync(shop.Own, "30.00", -5);

        var answers = await QueuedAsync(
            shop.Sales,
            ReceivableLock.Key(invoice.Id),
            () => shop.PayAsync(shop.Sales.Client, "60.00"),
            () => shop.PayAsync(shop.Sales.Client, "60.00"));

        await AssertOneOfTwoAsync(answers, TooMuch);
        Assert.Equal("20.00", Field(await shop.DebtAsync(), "total"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_payment_of_one_invoice_and_of_the_debt_at_once_never_overpay_it(bool debtFirst)
    {
        await using var shop = await OpenAsync("debt-mixed");
        var first = await shop.InvoiceAsync(shop.Own, "50.00", -8);
        var last = await shop.InvoiceAsync(shop.Own, "30.00", -5);
        Func<Task<HttpResponseMessage>> all = () => shop.PayAsync(shop.Sales.Client, "80.00");
        Func<Task<HttpResponseMessage>> one = () => shop.PayInvoiceAsync(last, "30.00");

        // Both wait for the key of the invoice they share; the debt holds or asks for the other invoice's too.
        var answers = await QueuedAsync(shop.Sales, ReceivableLock.Key(last.Id), debtFirst ? [all, one] : [one, all]);

        await AssertOneOfTwoAsync(answers, debtFirst ? "payments.exceeds_outstanding" : TooMuch);
        Assert.Equal(debtFirst ? "0.00" : "50.00", Field(await shop.DebtAsync(), "total"));
        if (!debtFirst)
        {
            Assert.Equal([Row(first, "50.00")], Rows(await shop.DebtAsync()));
        }
    }

    private static (string?, string?, bool, string?, string?) Sums(JsonElement debt) =>
        (Field(debt, "total"), Field(debt, "here"), debt.GetProperty("retailBuyer").GetBoolean(), Field(debt, "currency"), Field(debt, "customerName"));

    private static string Row(Sold invoice, string remaining) => $"invoice {invoice.Id} {invoice.Number} {remaining}";

    private static List<string> Rows(JsonElement debt) =>
        [.. debt.GetProperty("rows").EnumerateArray()
            .Select(row => $"{Field(row, "kind")} {row.GetProperty("id").GetGuid()} {Field(row, "number")} {Field(row, "remaining")}")];

    private static string? Field(JsonElement row, string name) =>
        row.TryGetProperty(name, out var value) ? value.GetString() : null;

    private static Dictionary<string, string> Key() => new() { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") };

    private static async Task RefusedAsync(Task<HttpResponseMessage> request, HttpStatusCode status, string code)
    {
        using var response = await request;
        Assert.Equal((status, code), (response.StatusCode, await SalesHarness.CodeOf(response)));
    }

    private static async Task OwnerAsync(Company shop, string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(shop.Sales.Handler.OwnerConnectionString, Ct);
        Assert.Equal(1, await TestDatabase.ExecuteAsync(owner, sql, Ct));
    }

    /// <summary>A signed-in member with exactly <paramref name="permissions"/>, limited to <paramref name="shops"/>.</summary>
    private async Task<(HttpClient Browser, string Email)> LimitedAsync(Company shop, string[] permissions, params Guid[] shops)
    {
        var member = await LocationScopeSetup.MemberAsync(host.Harness, shop.Sales.Client, "Sales");
        await LocationScopeSetup.GrantAsync(host.Harness, shop.Sales.Client, member.Email, permissions);
        await LocationScopeSetup.RestrictAsync(host.Harness, member.Email, shops);
        return (member.Browser, member.Email);
    }

    /// <summary>A company that pays no VAT and has started to keep its money here, with one shop, one customer and goods to sell.</summary>
    private async Task<Company> OpenAsync(string prefix)
    {
        var sales = SalesHarness.OnHost(host.Harness, prefix, "AZ", "AZN", taxId: "1400057421");
        await sales.InitializeAsync();
        await sales.StopVatAsync(Text(Today.AddDays(-400)));
        await sales.StartedAsync(Start);
        var company = new Company(sales, await sales.CreateProductAsync(vatRate: "np"))
        {
            Customer = await sales.CreateCustomerAsync(),
        };
        company.Own = await company.WarehouseAsync("MAIN");
        return company;
    }

    private sealed record Sold(Guid Id, string Number, Guid Line);

    private sealed class Company(SalesHarness sales, Guid product) : IAsyncDisposable
    {
        public SalesHarness Sales { get; } = sales;

        public Guid Own { get; set; }

        public Guid Customer { get; set; }

        public ValueTask DisposeAsync() => Sales.DisposeAsync();

        public static string Route(Guid customer) => $"/api/payments/customers/{customer}";

        public async Task<Guid> WarehouseAsync(string code)
        {
            var warehouse = await Sales.CreateWarehouseAsync(code);
            await Sales.TrackedAsync(() => Sales.ReceiveAsync(warehouse, product, 100m, 1.00m, Text(Start)));
            return warehouse;
        }

        /// <summary>A posted invoice of one piece at <paramref name="price"/>, dated <paramref name="days"/> from today.</summary>
        public async Task<Sold> InvoiceAsync(Guid shop, string price, int days) => await PostAsync(await DraftAsync(shop, price, days), price);

        public Task<Guid> DraftAsync(Guid shop, string price, int days) =>
            Sales.DraftAsync(
                Customer, shop, product, 1m, decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture), Text(Today.AddDays(days)));

        public async Task<Sold> PostAsync(Guid draft, string price)
        {
            JsonElement posted = default;
            await Sales.TrackedAsync(async () => posted = await Sales.PostAndReadAsync(draft));
            Assert.Equal(price, posted.GetProperty("gross").GetString());
            return new Sold(draft, posted.GetProperty("number").GetString()!, posted.GetProperty("lines")[0].GetProperty("id").GetGuid());
        }

        /// <summary>A posted return of the whole invoice.</summary>
        public async Task ReturnAsync(Sold invoice)
        {
            var note = await CreatedAsync(Sales.PostJsonAsync(
                $"/api/sales/invoices/{invoice.Id}/credit-notes",
                new { issueDate = Sales.Today, lines = new[] { new { invoiceLineId = invoice.Line, quantity = "1" } } }));
            await Sales.TrackedAsync(() => Sales.PostAndReadAsync(note.GetProperty("id").GetGuid()));
        }

        public async Task<Guid> OldDebtAsync(string number, string amount) =>
            (await SavedAsync(Sales, Line(Customer, number, amount)))[0];

        public Task<HttpResponseMessage> PayInvoiceAsync(Sold invoice, string amount) =>
            BffHarness.PostJsonAsync(
                Sales.Client, Payments, new { invoiceId = invoice.Id, amount, method = "bank", paymentDate = Sales.Today }, Key());

        public async Task InvoicePaidAsync(Sold invoice, string amount) =>
            await Sales.TrackedAsync(() => CreatedAsync(PayInvoiceAsync(invoice, amount)));

        public Task<HttpResponseMessage> PayAsync(HttpClient browser, string amount, string method = "cash", Guid? till = null) =>
            BffHarness.PostJsonAsync(browser, Route(Customer) + "/payment", new { method, amount, warehouseId = till }, Key());

        /// <summary>The unlimited member's payment of the debt, once the ledger has handled it.</summary>
        public async Task<JsonElement> PaidAsync(string amount, string method = "cash")
        {
            JsonElement paid = default;
            await Sales.TrackedAsync(async () => paid = await CreatedAsync(PayAsync(Sales.Client, amount, method)));
            return paid;
        }

        public async Task<JsonElement> ReadAsync(string path)
        {
            using var response = await Sales.Client.GetAsync(path, Ct);
            Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
            return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        }

        public Task<JsonElement> DebtAsync() => ReadAsync(Route(Customer) + "/debt");

        public Task<JsonElement> TakeAsync(Guid payment) => ReadAsync($"{Payments}/{payment}/take");

        public async Task<List<JsonElement>> PaymentsAsync() => [.. (await ReadAsync(Payments)).EnumerateArray()];

        public async Task<string?> TillAsync(Guid shop) =>
            (await ReadAsync("/api/payments/tills")).GetProperty("rows").EnumerateArray()
                .Single(row => row.GetProperty("warehouseId").GetGuid() == shop)
                .GetProperty("balance").GetString();

        /// <summary>What the report says customers owe is what the ledger says.</summary>
        public async Task AssertBookedAsync()
        {
            var reconciliation = (await ReadAsync($"/api/reporting/receivables?asOf={Sales.Today}")).GetProperty("reconciliation");
            Assert.Equal(
                ("0.00", 0),
                (reconciliation.GetProperty("difference").GetString(), reconciliation.GetProperty("pendingPostings").GetInt32()));
        }
    }
}
