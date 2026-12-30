using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// Cash given back on an invoice is at most the cash taken on it, unless the member may also undo payments (decision 159). Money that
/// came by card or bank cannot leave a till as notes. An Azerbaijani company that pays no VAT sells 4 pieces at 25.00.
/// </summary>
public sealed class RefundCashTests(PostgresFixture postgres, RefundHost host)
    : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<RefundHost>
{
    private const string Above = "payments.cash_above_taken";

    private SalesHarness _sales = null!;

    private Guid _shop;

    private Guid _customer;

    private Guid _product;

    private HttpClient _seller = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private DateOnly CompanyToday => DateOnly.Parse(_sales.Today, CultureInfo.InvariantCulture);

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        host.Reads.Change = null;
        _sales = SalesHarness.OnHost(host.Harness, "refund-cash", "AZ", "AZN");
        await _sales.InitializeAsync();
        _shop = await _sales.CreateWarehouseAsync();
        _customer = await _sales.CreateCustomerAsync();
        _product = await _sales.CreateProductAsync(vatRate: "18");
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(_shop, _product, 100m, 10m));
        await _sales.StopVatAsync("2026-01-01");
        _seller = (await MemberAsync(host.Harness, _sales.Client, "Sales")).Browser;
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Theory]
    [InlineData("bank")]
    [InlineData("card")]
    public async Task Cash_goes_back_up_to_the_cash_paid_and_the_rest_goes_back_another_way(string other)
    {
        var invoice = await InvoiceAsync();
        await PayAsync(invoice, "30.00", "cash");
        await PayAsync(invoice, "70.00", other);
        await CreditAsync(invoice);

        await RefusedAsync(SellerGivesAsync(invoice, "30.01"), HttpStatusCode.Conflict, Above);
        await CreatedAsync(SellerGivesAsync(invoice, "20.00"));
        await RefusedAsync(SellerGivesAsync(invoice, "10.01"), HttpStatusCode.Conflict, Above);
        await CreatedAsync(SellerGivesAsync(invoice, "10.00"));
        await RefusedAsync(SellerGivesAsync(invoice, "0.01"), HttpStatusCode.Conflict, Above);

        await CreatedAsync(SellerGivesAsync(invoice, "70.00", other));
    }

    [Fact]
    public async Task The_refusal_says_how_much_may_still_go_back_in_cash_only_to_who_may_read_payments()
    {
        var invoice = await InvoiceAsync();
        await PayAsync(invoice, "30.00", "cash");
        await PayAsync(invoice, "70.00", "bank");
        await CreditAsync(invoice);

        var told = await (await SellerGivesAsync(invoice, "30.01")).Content.ReadFromJsonAsync<JsonElement>(Ct);

        Assert.Equal(("30.00", "AZN"), (told.GetProperty("most").GetString(), told.GetProperty("currency").GetString()));
        Assert.StartsWith("At most 30.00 AZN of the cash taken on this invoice", told.GetProperty("title").GetString());

        // A role that gives money back without reading payments is told no sum.
        await AddRoleAsync("Refunds only", "sales.read", "payments.refund");
        var blind = (await MemberAsync(host.Harness, _sales.Client, "Refunds only")).Browser;
        var response = await RefundAsync(blind, invoice, "30.01", "cash");
        var untold = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

        Assert.Equal((HttpStatusCode.Conflict, Above), (response.StatusCode, untold.GetProperty("code").GetString()));
        Assert.False(untold.TryGetProperty("most", out _));
        Assert.DoesNotMatch("[0-9]", untold.GetProperty("title").GetString()!);
    }

    [Fact]
    public async Task On_an_order_too_who_may_not_read_payments_is_told_no_sum()
    {
        var order = await OrderAsync("4");
        await TakeAsync(order, "20.00", "cash");
        await TakeAsync(order, "40.00", "bank");
        await AddRoleAsync("Refunds only", "sales.read", "payments.refund");
        var blind = (await MemberAsync(host.Harness, _sales.Client, "Refunds only")).Browser;

        var response = await AdvanceCalls.GiveBackAsync(blind, order, "20.01", "cash");
        var untold = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

        Assert.Equal((HttpStatusCode.Conflict, Above), (response.StatusCode, untold.GetProperty("code").GetString()));
        Assert.False(untold.TryGetProperty("most", out _));
        Assert.False(untold.TryGetProperty("currency", out _));
        Assert.DoesNotMatch("[0-9]", untold.GetProperty("title").GetString()!);
    }

    [Fact]
    public async Task The_refusal_names_the_amount_field_and_leaves_nothing_behind()
    {
        var invoice = await PaidByBankAndReturnedAsync();

        var response = await SellerGivesAsync(invoice, "10.00");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(Above, problem.GetProperty("code").GetString());
        Assert.True(problem.GetProperty("errors").TryGetProperty("/amount", out _));
        var paid = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/payments/receivables/{invoice.Id}", Ct);
        Assert.Equal("100.00", paid.GetProperty("refundable").GetString());
    }

    [Theory]
    [InlineData("Accountant")]
    [InlineData("Admin")]
    public async Task Who_may_undo_payments_gives_more_cash_than_was_taken(string role)
    {
        var invoice = await InvoiceAsync();
        await PayAsync(invoice, "40.00", "cash");
        await PayAsync(invoice, "60.00", "bank");
        await CreditAsync(invoice);
        var member = await MemberAsync(host.Harness, _sales.Client, role);

        await CreatedAsync(RefundCompany.RefundAsync(member.Browser, invoice, "70.00", "cash"));

        // What that gave back above the cash taken is not there to be given a second time.
        await RefusedAsync(SellerGivesAsync(invoice, "0.01"), HttpStatusCode.Conflict, Above);
        await CreatedAsync(SellerGivesAsync(invoice, "30.00", "bank"));
    }

    [Fact]
    public async Task An_undone_cash_payment_is_not_cash_taken()
    {
        var invoice = await InvoiceAsync();
        var mistake = await PayAsync(invoice, "100.00", "cash");
        await CreatedAsync(RefundCompany.UndoAsync(_sales.Client, mistake, CompanyToday));
        await PayAsync(invoice, "100.00", "bank");
        await CreditAsync(invoice);

        await RefusedAsync(SellerGivesAsync(invoice, "0.01"), HttpStatusCode.Conflict, Above);
    }

    [Fact]
    public async Task An_undone_cash_refund_leaves_its_cash_to_be_given_back()
    {
        var invoice = await InvoiceAsync();
        await PayAsync(invoice, "40.00", "cash");
        await PayAsync(invoice, "60.00", "bank");
        await CreditAsync(invoice);
        var mistake = (await CreatedAsync(SellerGivesAsync(invoice, "40.00"))).GetProperty("id").GetGuid();

        await CreatedAsync(RefundCompany.UndoRefundAsync(_sales.Client, mistake, CompanyToday));

        await RefusedAsync(SellerGivesAsync(invoice, "40.01"), HttpStatusCode.Conflict, Above);
        await CreatedAsync(SellerGivesAsync(invoice, "40.00"));
    }

    [Fact]
    public async Task A_repeated_key_answers_the_same_refund_though_no_cash_is_left()
    {
        var invoice = await InvoiceAsync();
        await PayAsync(invoice, "40.00", "cash");
        await PayAsync(invoice, "60.00", "bank");
        await CreditAsync(invoice);

        var first = await CreatedAsync(SellerGivesAsync(invoice, "40.00", key: "cash-once"));
        var second = await CreatedAsync(SellerGivesAsync(invoice, "40.00", key: "cash-once"));

        Assert.Equal(first.GetProperty("id").GetGuid(), second.GetProperty("id").GetGuid());
        await RefusedAsync(SellerGivesAsync(invoice, "40.00"), HttpStatusCode.Conflict, Above);
    }

    [Fact]
    public async Task Two_refunds_at_once_do_not_both_take_the_last_cash()
    {
        var invoice = await InvoiceAsync();
        await PayAsync(invoice, "60.00", "cash");
        await PayAsync(invoice, "40.00", "bank");
        await CreditAsync(invoice);

        var answers = await Task.WhenAll(SellerGivesAsync(invoice, "40.00"), SellerGivesAsync(invoice, "40.00"));

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], answers.Select(answer => answer.StatusCode).Order());
        Assert.Equal(Above, await SalesHarness.CodeOf(answers.Single(answer => answer.StatusCode == HttpStatusCode.Conflict)));
    }

    [Theory]
    [InlineData("100.00", "0.00", "100.00")]
    [InlineData("60.00", "40.00", "60.00")]
    public async Task The_cash_of_an_order_that_the_invoice_used_counts_as_taken_on_it(string cash, string bank, string mayGo)
    {
        var order = await OrderAsync("4");
        await TakeAsync(order, cash, "cash");
        await TakeAsync(order, bank, "bank");
        var invoice = await UsedAsync(order, "4");
        await CreditAsync(invoice);
        var above = (Money(mayGo) + 0.01m).ToString("0.00", CultureInfo.InvariantCulture);

        if (Money(mayGo) < 100m)
        {
            await RefusedAsync(SellerGivesAsync(invoice, above), HttpStatusCode.Conflict, Above);
        }

        await CreatedAsync(SellerGivesAsync(invoice, mayGo));
    }

    [Fact]
    public async Task An_invoice_that_gave_back_part_of_the_orders_cash_gives_back_the_rest()
    {
        var order = await OrderAsync("4");
        await TakeAsync(order, "60.00", "cash");
        await TakeAsync(order, "40.00", "bank");
        var invoice = await UsedAsync(order, "4");
        await CreditAsync(invoice);

        await CreatedAsync(SellerGivesAsync(invoice, "20.00"));

        await RefusedAsync(SellerGivesAsync(invoice, "40.01"), HttpStatusCode.Conflict, Above);
        await CreatedAsync(SellerGivesAsync(invoice, "40.00"));
    }

    [Fact]
    public async Task Undone_cash_on_an_order_is_not_cash_taken()
    {
        var order = await OrderAsync("4");
        Guid mistake = default;
        await _sales.TrackedAsync(async () => mistake = await _sales.TakenAsync(order, "100.00", "cash"));
        await CreatedAsync(_sales.UndoAdvanceAsync(mistake));
        await TakeAsync(order, "100.00", "bank");
        var invoice = await UsedAsync(order, "4");
        await CreditAsync(invoice);

        await RefusedAsync(SellerGivesAsync(invoice, "0.01"), HttpStatusCode.Conflict, Above);
    }

    [Theory]
    [InlineData("cash", "100.00")]
    [InlineData("bank", "30.00")]
    public async Task The_cash_paid_at_the_counter_adds_to_the_orders_cash(string atCounter, string mayGo)
    {
        var order = await OrderAsync("4");
        await TakeAsync(order, "30.00", "cash");
        var invoice = await UsedAsync(order, "4");
        await PayAsync(invoice, "70.00", atCounter);
        await CreditAsync(invoice);

        if (atCounter != "cash")
        {
            await RefusedAsync(SellerGivesAsync(invoice, "30.01"), HttpStatusCode.Conflict, Above);
        }

        await CreatedAsync(SellerGivesAsync(invoice, mayGo));
    }

    [Fact]
    public async Task While_the_order_holds_money_it_keeps_the_cash()
    {
        var order = await OrderAsync("8");
        await TakeAsync(order, "100.00", "cash");
        await TakeAsync(order, "100.00", "bank");
        var invoice = await UsedAsync(order, "4");
        await CreditAsync(invoice);

        // The order still holds 100.00 and may give it back as notes, so none of them is in the invoice.
        await RefusedAsync(SellerGivesAsync(invoice, "0.01"), HttpStatusCode.Conflict, Above);

        // Once what it holds has gone back by bank, the notes are the invoice's.
        await CreatedAsync(_sales.GiveBackAsync(order, "100.00", "bank"));
        await CreatedAsync(SellerGivesAsync(invoice, "100.00"));
    }

    [Fact]
    public async Task Cash_the_order_gave_back_is_not_given_back_again_on_the_invoice()
    {
        var order = await OrderAsync("8");
        await TakeAsync(order, "100.00", "cash");
        await TakeAsync(order, "100.00", "bank");
        var invoice = await UsedAsync(order, "4");
        await CreditAsync(invoice);

        await CreatedAsync(_sales.GiveBackAsync(order, "100.00", "cash"));

        await RefusedAsync(SellerGivesAsync(invoice, "0.01"), HttpStatusCode.Conflict, Above);
    }

    [Fact]
    public async Task Two_invoices_of_one_order_share_its_cash()
    {
        var order = await OrderAsync("8");
        await TakeAsync(order, "100.00", "cash");
        await TakeAsync(order, "100.00", "bank");
        var one = await UsedAsync(order, "4");
        var two = await UsedAsync(order, "4");
        await CreditAsync(one);
        await CreditAsync(two);

        await CreatedAsync(SellerGivesAsync(one, "60.00"));

        await RefusedAsync(SellerGivesAsync(two, "40.01"), HttpStatusCode.Conflict, Above);
        await CreatedAsync(SellerGivesAsync(two, "40.00"));
        await RefusedAsync(SellerGivesAsync(one, "0.01"), HttpStatusCode.Conflict, Above);
        await CreatedAsync(SellerGivesAsync(two, "60.00", "bank"));
    }

    [Fact]
    public async Task Refunds_of_two_invoices_of_one_order_wait_for_each_other()
    {
        var order = await OrderAsync("8");
        await TakeAsync(order, "100.00", "cash");
        await TakeAsync(order, "100.00", "bank");
        var one = await UsedAsync(order, "4");
        var two = await UsedAsync(order, "4");
        await CreditAsync(one);
        await CreditAsync(two);

        var answers = await _sales.QueuedAsync(order, () => SellerGivesAsync(one, "100.00"), () => SellerGivesAsync(two, "100.00"));

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Conflict), (answers[0].StatusCode, answers[1].StatusCode));
        Assert.Equal(Above, await SalesHarness.CodeOf(answers[1]));
    }

    [Fact]
    public async Task A_refund_waits_for_money_that_is_leaving_the_order()
    {
        var order = await OrderAsync("8");
        await TakeAsync(order, "100.00", "cash");
        await TakeAsync(order, "100.00", "bank");
        var invoice = await UsedAsync(order, "4");
        await CreditAsync(invoice);

        var answers = await _sales.QueuedAsync(
            order, () => _sales.GiveBackAsync(order, "100.00", "cash"), () => SellerGivesAsync(invoice, "100.00"));

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Conflict), (answers[0].StatusCode, answers[1].StatusCode));
        Assert.Equal(Above, await SalesHarness.CodeOf(answers[1]));
    }

    [Fact]
    public async Task A_refund_waits_for_an_undo_of_cash_paid_on_another_invoice_of_the_order()
    {
        var order = await OrderAsync("8");
        await TakeAsync(order, "100.00", "cash");
        var small = await UsedAsync(order, "2");
        var large = await UsedAsync(order, "6");
        var mistake = await PayAsync(large, "50.00", "cash");
        await PayAsync(large, "50.00", "bank");
        await CreditAsync(small, "2");
        await CreditAsync(large, "6");

        // 50.00 paid on the large invoice and 50.00 of the order's money leave the small one its 50.00.
        await CreatedAsync(SellerGivesAsync(large, "100.00"));

        var answers = await _sales.QueuedAsync(
            order, () => RefundCompany.UndoAsync(_sales.Client, mistake, CompanyToday), () => SellerGivesAsync(small, "50.00"));

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Conflict), (answers[0].StatusCode, answers[1].StatusCode));
        Assert.Equal(Above, await SalesHarness.CodeOf(answers[1]));
    }

    [Fact]
    public async Task Money_taken_back_to_the_order_is_no_longer_the_invoices_cash()
    {
        var order = await OrderAsync("4");
        await TakeAsync(order, "100.00", "cash");
        var (invoiceId, application) = await _sales.UsedAsync(order, "4");
        await CreatedAsync(_sales.TakeBackAsync(application));
        var invoice = await ReadInvoiceAsync(invoiceId);
        await PayAsync(invoice, "100.00", "bank");
        await CreditAsync(invoice);

        await RefusedAsync(SellerGivesAsync(invoice, "0.01"), HttpStatusCode.Conflict, Above);
    }

    [Fact]
    public async Task An_invoice_gets_no_more_cash_from_the_order_than_it_used()
    {
        var order = await OrderAsync("8");
        await TakeAsync(order, "200.00", "cash");
        var (firstId, application) = await _sales.UsedAsync(order, "4");
        var second = await UsedAsync(order, "4");
        await CreatedAsync(_sales.TakeBackAsync(application));
        var first = await ReadInvoiceAsync(firstId);
        await PayAsync(first, "100.00", "bank");
        await CreditAsync(first);
        await CreditAsync(second);

        // The order's notes are in the second invoice and back on the order; none are left in the first, which now was paid by bank.
        await RefusedAsync(SellerGivesAsync(first, "0.01"), HttpStatusCode.Conflict, Above);
        await CreatedAsync(SellerGivesAsync(second, "100.00"));
    }

    [Fact]
    public async Task A_member_limited_to_a_shop_has_the_same_limit_there_and_sees_no_other_shops_invoice()
    {
        var other = await _sales.CreateWarehouseAsync("SECOND");
        var invoice = await InvoiceAsync();
        await PayAsync(invoice, "40.00", "cash");
        await PayAsync(invoice, "60.00", "bank");
        await CreditAsync(invoice);
        var here = await MemberAsync(host.Harness, _sales.Client, "Sales");
        await RestrictAsync(host.Harness, here.Email, _shop);
        var there = await MemberAsync(host.Harness, _sales.Client, "Sales");
        await RestrictAsync(host.Harness, there.Email, other);

        await RefusedAsync(
            RefundCompany.RefundAsync(there.Browser, invoice, "10.00", "cash"), HttpStatusCode.NotFound, "payments.invoice_not_found");
        await RefusedAsync(RefundCompany.RefundAsync(here.Browser, invoice, "40.01", "cash"), HttpStatusCode.Conflict, Above);
        await CreatedAsync(RefundCompany.RefundAsync(here.Browser, invoice, "40.00", "cash"));
    }

    private static decimal Money(string amount) => decimal.Parse(amount, CultureInfo.InvariantCulture);

    private async Task<PostedInvoice> InvoiceAsync()
    {
        var draft = await _sales.DraftAsync(_customer, _shop, _product, 4m, 25.00m, _sales.Today);
        await _sales.TrackedAsync(() => _sales.PostAndReadAsync(draft));
        return await ReadInvoiceAsync(draft);
    }

    private async Task<PostedInvoice> ReadInvoiceAsync(Guid invoice)
    {
        var read = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/sales/invoices/{invoice}", Ct);
        return new PostedInvoice(invoice, read.GetProperty("lines")[0].GetProperty("id").GetGuid());
    }

    private async Task<PostedInvoice> PaidByBankAndReturnedAsync()
    {
        var invoice = await InvoiceAsync();
        await PayAsync(invoice, "100.00", "bank");
        await CreditAsync(invoice);
        return invoice;
    }

    private Task<Guid> OrderAsync(string quantity) => _sales.AdvanceOrderAsync(_customer, _shop, _product, quantity, "25.00");

    /// <summary>Takes money on the order; nothing when the amount is zero.</summary>
    private async Task TakeAsync(Guid order, string amount, string method)
    {
        if (Money(amount) > 0m)
        {
            await _sales.TrackedAsync(() => _sales.TakenAsync(order, amount, method));
        }
    }

    private async Task<PostedInvoice> UsedAsync(Guid order, string quantity)
    {
        var invoice = await _sales.SoldAsync(order, quantity);
        await _sales.TrackedAsync(() => _sales.PostAndReadAsync(invoice));
        return await ReadInvoiceAsync(invoice);
    }

    private async Task<Guid> PayAsync(PostedInvoice invoice, string amount, string method) =>
        (await CreatedAsync(_sales.PostJsonAsync(
            "/api/payments/payments",
            new { invoiceId = invoice.Id, amount, method, paymentDate = _sales.Today }))).GetProperty("id").GetGuid();

    /// <summary>The whole invoice returned, so that the company owes the buyer what was paid.</summary>
    private async Task CreditAsync(PostedInvoice invoice, string quantity = "4")
    {
        var note = (await CreatedAsync(_sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice.Id}/credit-notes",
            new { issueDate = _sales.Today, lines = new[] { new { invoiceLineId = invoice.Line, quantity } } }))).GetProperty("id").GetGuid();
        await _sales.TrackedAsync(() => _sales.PostAndReadAsync(note));
    }

    /// <summary>A role no company starts with, written as the table owner.</summary>
    private async Task AddRoleAsync(string name, params string[] permissions)
    {
        var tenant = _sales.Tenant.Value;
        var role = Guid.CreateVersion7();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(host.Harness.OwnerConnectionString, Ct);
        await TestDatabase.ExecuteAsync(
            owner, $"INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES ('{role}', '{tenant}', '{name}')", Ct);
        foreach (var permission in permissions)
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) VALUES ('{role}', '{permission}', '{tenant}')",
                Ct);
        }
    }

    /// <summary>A refund by a member who may give money back and may not undo payments.</summary>
    private Task<HttpResponseMessage> SellerGivesAsync(PostedInvoice invoice, string amount, string method = "cash", string? key = null) =>
        RefundCompany.RefundAsync(_seller, invoice, amount, method, method == "cash" ? null : CompanyToday, key: key);
}
