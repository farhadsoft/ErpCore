using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Payments.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static ErpCore.IntegrationTests.Payments.RefundCompany;
using static ErpCore.IntegrationTests.Payments.SupplierPaymentCalls;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// Whom the company owes and what paying them changes (GH #81, plan money out PR 5). The company is not a VAT payer; its first receipt,
/// of 1000.00, came from nobody named.
/// </summary>
public sealed class SupplierPaymentTests(PostgresFixture postgres, RefundHost host) : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private static readonly string[] PayableColumns = ["supplierId", "supplierName", "receipts", "since", "owed"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await host.EnsureStartedAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Payments_close_the_opening_debt_and_then_the_receipts_as_they_were_posted()
    {
        await using var company = await BuyerAsync("pay-order");
        var sales = company.Sales;
        var (supplier, other) = (await sales.SupplierAsync(), await sales.SupplierAsync("Beta MMC"));

        // Posted first with the later date, so neither the date nor the time of typing can be mistaken for the order.
        var first = await sales.BoughtAsync(company.Shop, company.Product, supplier, "100.00", Text(Today.AddDays(-2)));
        var second = await sales.BoughtAsync(company.Shop, company.Product, supplier, "50.00", Text(Today.AddDays(-8)));
        Assert.Equal(["150.00", "receipt 100.00 0.00 100.00", "receipt 50.00 0.00 50.00"], await sales.DebtAsync(supplier));
        await sales.OwedBeforeAsync(supplier, "30.00");
        Assert.Equal(
            ["180.00", "opening 30.00 0.00 30.00", "receipt 100.00 0.00 100.00", "receipt 50.00 0.00 50.00"], await sales.DebtAsync(supplier));

        await sales.PaidSupplierAsync(supplier, "80.00", "180.00");
        Assert.Equal(["100.00", "receipt 100.00 50.00 50.00", "receipt 50.00 0.00 50.00"], await sales.DebtAsync(supplier));
        Assert.Equal(
            [50.00m, 0.00m, null, null],
            await PaidPartsAsync(sales, (supplier, first), (supplier, second), (supplier, Guid.CreateVersion7()), (other, first)));

        await sales.PaidSupplierAsync(supplier, "50.00", "100.00");
        Assert.Equal(["50.00", "receipt 50.00 0.00 50.00"], await sales.DebtAsync(supplier));
        Assert.Equal([100.00m, 0.00m], await PaidPartsAsync(sales, (supplier, first), (supplier, second)));
    }

    [Fact]
    public async Task The_list_of_debts_starts_with_the_oldest_and_ends_with_goods_from_nobody_named()
    {
        await using var company = await BuyerAsync("pay-list");
        var sales = company.Sales;
        var (alfa, beta, paid) = (await sales.SupplierAsync(), await sales.SupplierAsync("Beta MMC"), await sales.SupplierAsync("Paid MMC"));
        await sales.BoughtAsync(company.Shop, company.Product, alfa, "100.00", Text(Today.AddDays(-2)));
        await sales.BoughtAsync(company.Shop, company.Product, alfa, "20.00", Text(Today.AddDays(-1)));
        await sales.BoughtAsync(company.Shop, company.Product, beta, "40.00", Text(Today.AddDays(-5)));
        await sales.BoughtAsync(company.Shop, company.Product, paid, "5.00", Text(Today.AddDays(-9)));
        await sales.PaidSupplierAsync(paid, "5.00", "5.00");

        var list = await company.ReadAsync(Payables);

        Assert.Equal(("1160.00", 2, "PLN"), (list.GetProperty("total").GetString(), list.GetProperty("suppliers").GetInt32(), list.GetProperty("currency").GetString()));
        Assert.Equal(
            [
                $"{beta} Beta MMC 1 {Text(Today.AddDays(-5))} 40.00",
                $"{alfa} Alfa MMC 2 {Text(Today.AddDays(-2))} 120.00",
                $"  1 {Text(Today)} 1000.00",
            ],
            list.GetProperty("rows").EnumerateArray().Select(row => string.Join(
                ' ', PayableColumns.Select(name => row.GetProperty(name).ToString()))));
        Assert.Equal(["0.00"], await sales.DebtAsync(paid));
    }

    [Fact]
    public async Task A_cash_payment_leaves_the_till_and_its_undo_brings_money_and_debt_back()
    {
        await using var company = await BuyerAsync("pay-till");
        var sales = company.Sales;
        await sales.OpenedAsync("300.00", shop: company.Shop, date: Today.AddDays(-10));
        var supplier = await sales.SupplierAsync();
        await sales.BoughtAsync(company.Shop, company.Product, supplier, "100.00", Text(Today.AddDays(-2)));

        var payment = await sales.PaidSupplierAsync(supplier, "60.00", "100.00", "cash", company.Shop);
        Assert.Equal(("60.00", "240.00"), await TillAsync(company));
        var row = Assert.Single(await ListAsync(company));
        Assert.Equal(
            ($"TO/{Today.Year}/0001", "Alfa MMC", "60.00", "cash", company.Shop, "posted"),
            (row.GetProperty("number").GetString(), row.GetProperty("supplierName").GetString(), row.GetProperty("amount").GetString(),
                row.GetProperty("method").GetString(), row.GetProperty("warehouseId").GetGuid(), row.GetProperty("books").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(row.GetProperty("employeeName").GetString()));

        var undo = await sales.MoveUndoneAsync(SupplierPayments, payment);
        Assert.Equal(("0.00", "300.00"), await TillAsync(company));
        Assert.Equal(["100.00", "receipt 100.00 0.00 100.00"], await sales.DebtAsync(supplier));
        await RefusedAsync(sales.UndoMoveAsync(SupplierPayments, payment), HttpStatusCode.Conflict, "payments.already_reversed");
        await RefusedAsync(sales.UndoMoveAsync(SupplierPayments, undo), HttpStatusCode.UnprocessableEntity, "payments.not_reversible");
        await RefusedAsync(sales.UndoMoveAsync(SupplierPayments, Guid.CreateVersion7()), HttpStatusCode.NotFound, "payments.supplier_payment_not_found");

        var rows = await ListAsync(company);
        Assert.Equal(["-60.00", "60.00"], rows.Select(found => found.GetProperty("amount").GetString()!).Order(StringComparer.Ordinal));
        Assert.Single(rows.Select(found => found.GetProperty("number").GetString()).Distinct());
        Assert.Equal(undo, rows.Single(found => found.GetProperty("id").GetGuid() == payment).GetProperty("reversedById").GetGuid());
        Assert.Empty(await ListAsync(company, $"?supplierId={Guid.CreateVersion7()}"));
        Assert.Empty(await ListAsync(company, $"?to={Text(Today.AddDays(-1))}"));

        // What a supplier was paid is nobody's expense and no payment of a customer.
        Assert.Empty((await sales.ExpensesAsync()).GetProperty("rows").EnumerateArray());
        Assert.Empty(await company.RowsAsync());
    }

    [Fact]
    public async Task A_payment_is_for_the_debt_the_user_saw_and_never_more_than_was_owed_on_its_date()
    {
        await using var company = await BuyerAsync("pay-most");
        var sales = company.Sales;
        var supplier = await sales.SupplierAsync();
        await RefusedAsync(sales.PaySupplierAsync(supplier, "1.00", "0.00"), HttpStatusCode.Conflict, "payments.exceeds_outstanding");
        await sales.BoughtAsync(company.Shop, company.Product, supplier, "100.00", Text(Today.AddDays(-4)));
        await sales.BoughtAsync(company.Shop, company.Product, supplier, "50.00", Text(Today.AddDays(-1)));

        var changed = await ProblemAsync(sales.PaySupplierAsync(supplier, "10.00", "100.00"), HttpStatusCode.Conflict, "payments.debt_changed");
        Assert.Equal("150.00", changed.GetProperty("owed").GetString());
        var over = await ProblemAsync(sales.PaySupplierAsync(supplier, "150.01", "150.00"), HttpStatusCode.Conflict, "payments.exceeds_outstanding");
        Assert.Equal(("150.00", false), (over.GetProperty("most").GetString(), over.TryGetProperty("date", out _)));
        foreach (var (day, amount, most) in new[] { (Today.AddDays(-5), "0.01", "0.00"), (Today.AddDays(-4), "100.01", "100.00") })
        {
            var early = await ProblemAsync(
                sales.PaySupplierAsync(supplier, amount, "150.00", date: Text(day)), HttpStatusCode.Conflict, "payments.exceeds_outstanding");
            Assert.Equal((most, Text(day)), (early.GetProperty("most").GetString(), early.GetProperty("date").GetString()));
        }

        Assert.Empty(await ListAsync(company));
        await sales.PaidSupplierAsync(supplier, "100.00", "150.00", date: Text(Today.AddDays(-4)));
        await sales.PaidSupplierAsync(supplier, "50.00", "50.00");
        Assert.Equal(["0.00"], await sales.DebtAsync(supplier));
    }

    /// <summary>What was owed on a past day was paid since: a payment dated before that would leave the supplier owing the company.</summary>
    [Fact]
    public async Task A_payment_dated_back_never_takes_what_a_later_payment_took()
    {
        await using var company = await BuyerAsync("pay-back");
        var sales = company.Sales;
        var supplier = await sales.SupplierAsync();
        var (paid, bought) = (Text(Today.AddDays(-3)), Text(Today.AddDays(-1)));
        await sales.BoughtAsync(company.Shop, company.Product, supplier, "100.00", Text(Today.AddDays(-10)));
        await sales.PaidSupplierAsync(supplier, "70.00", "100.00", date: paid);
        await sales.BoughtAsync(company.Shop, company.Product, supplier, "100.00", bought);

        var refused = await ProblemAsync(
            sales.PaySupplierAsync(supplier, "30.01", "130.00", date: Text(Today.AddDays(-8))), HttpStatusCode.Conflict, "payments.exceeds_outstanding");
        Assert.Equal(("30.00", paid), (refused.GetProperty("most").GetString(), refused.GetProperty("date").GetString()));
        Assert.Single(await ListAsync(company));

        await sales.PaidSupplierAsync(supplier, "30.00", "130.00", date: Text(Today.AddDays(-8)));
        await sales.PaidSupplierAsync(supplier, "100.00", "100.00", date: bought);
        Assert.Equal(["0.00"], await sales.DebtAsync(supplier));
    }

    [Fact]
    public async Task Two_payments_at_once_never_both_take_the_debt()
    {
        await using var company = await BuyerAsync("pay-race");
        var sales = company.Sales;
        var supplier = await sales.SupplierAsync();
        await sales.BoughtAsync(company.Shop, company.Product, supplier, "100.00");

        var answers = await AtOnceAsync("payments.money_out", () => sales.PaySupplierAsync(supplier, "100.00", "100.00"));

        Assert.Equal([null, "payments.debt_changed"], answers);
        Assert.Equal(["0.00"], await sales.DebtAsync(supplier));
    }

    [Fact]
    public async Task Two_opening_debts_of_one_supplier_at_once_leave_one()
    {
        await using var company = await BuyerAsync("owe-race");
        var supplier = await company.Sales.SupplierAsync();

        var answers = await AtOnceAsync("payments.supplier_opening_debts", () => company.Sales.OweAsync((supplier, "100.00")));

        Assert.Equal([null, "payments.supplier_debt_exists"], answers);
        Assert.Equal(["100.00", "opening 100.00 0.00 100.00"], await company.Sales.DebtAsync(supplier));
    }

    [Fact]
    public async Task What_a_payment_cannot_be_is_refused_and_leaves_nothing()
    {
        await using var company = await BuyerAsync("pay-refused");
        var sales = company.Sales;
        var supplier = await sales.SupplierAsync();
        await sales.BoughtAsync(company.Shop, company.Product, supplier, "100.00", Text(Today.AddDays(-9)));
        var gone = (await CreatedAsync(sales.PostJsonAsync("/api/identity/employees", new { name = "Gone" }))).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await sales.PutJsonAsync($"/api/identity/employees/{gone}", new { name = "Gone", isActive = false })).StatusCode);
        await using var stranger = SalesHarness.OnHost(host.Harness, "pay-stranger");
        await stranger.InitializeAsync();
        var theirs = await stranger.SupplierAsync();
        var today = Text(Today);

        foreach (var (body, status, code) in new (object, HttpStatusCode, string)[]
                 {
                     (PaymentBody(supplier, "10.00", "100.00", today, "card"), HttpStatusCode.BadRequest, "payments.method_invalid"),
                     (PaymentBody(supplier, "10.00", "100.00", today, method: null), HttpStatusCode.BadRequest, "payments.method_invalid"),
                     (PaymentBody(supplier, "10.00", "100.00", "26.12.2026"), HttpStatusCode.BadRequest, "payments.date_invalid"),
                     (PaymentBody(supplier, "0.00", "100.00", today), HttpStatusCode.BadRequest, "payments.amount_invalid"),
                     (PaymentBody(supplier, "10.001", "100.00", today), HttpStatusCode.BadRequest, "payments.amount_format"),
                     (PaymentBody(supplier, "10.00", "100.00", Text(Today.AddDays(1))), HttpStatusCode.BadRequest, "payments.date_future"),
                     (PaymentBody(supplier, "10.00", "100.00", Text(Today.AddDays(-11))), HttpStatusCode.BadRequest, "payments.before_start_date"),
                     (PaymentBody(Guid.CreateVersion7(), "10.00", "0.00", today), HttpStatusCode.NotFound, "payments.supplier_not_found"),
                     (PaymentBody(theirs, "10.00", "0.00", today), HttpStatusCode.NotFound, "payments.supplier_not_found"),
                     (PaymentBody(supplier, "10.00", "100.00", today, employee: Guid.CreateVersion7()), HttpStatusCode.BadRequest, "identity.employee_unknown"),
                     (PaymentBody(supplier, "10.00", "100.00", today, employee: gone), HttpStatusCode.Conflict, "identity.employee_inactive"),
                 })
        {
            var response = await SendAsync(sales.Client, SupplierPayments, body);
            Assert.Equal((status, code), (response.StatusCode, await SalesHarness.CodeOf(response)));
        }

        await RefusedAsync(
            sales.PostJsonAsync(SupplierPayments, PaymentBody(supplier, "10.00", "100.00", today)), HttpStatusCode.BadRequest, "payments.key_required");
        await CloseAsync(sales, Today.AddDays(-3));
        await RefusedAsync(
            sales.PaySupplierAsync(supplier, "10.00", "100.00", date: Text(Today.AddDays(-3))), HttpStatusCode.BadRequest, "identity.period_closed");

        Assert.Empty(await ListAsync(company));
        await RefusedAsync(stranger.Client.GetAsync($"{Payables}/{supplier}", Ct), HttpStatusCode.Conflict, "payments.supplier_debts_vat_payer");
    }

    [Fact]
    public async Task A_vat_payer_is_shown_no_debts_and_writes_none_but_can_undo_a_payment()
    {
        await using var company = await BuyerAsync("pay-vat");
        var sales = company.Sales;
        var supplier = await sales.SupplierAsync();
        await sales.BoughtAsync(company.Shop, company.Product, supplier, "100.00", Text(Today.AddDays(-5)));
        var payment = await sales.PaidSupplierAsync(supplier, "10.00", "100.00", date: Text(Today.AddDays(-5)));
        await sales.VatStatusAsync(Text(Today), isPayer: true);

        foreach (var call in new Func<Task<HttpResponseMessage>>[]
                 {
                     () => sales.Client.GetAsync(Payables, Ct),
                     () => sales.Client.GetAsync($"{Payables}/{supplier}", Ct),
                     () => sales.PaySupplierAsync(supplier, "10.00", "90.00"),
                     () => sales.PaySupplierAsync(supplier, "10.00", "90.00", date: Text(Today.AddDays(-5))),
                     () => sales.OweAsync((supplier, "10.00")),
                 })
        {
            await RefusedAsync(call(), HttpStatusCode.Conflict, "payments.supplier_debts_vat_payer");
        }

        Assert.Single(await ListAsync(company));
        await CreatedAsync(sales.UndoMoveAsync(SupplierPayments, payment));
    }

    [Fact]
    public async Task A_payment_dated_while_the_company_paid_vat_is_refused()
    {
        await using var company = await BuyerAsync("pay-vat-then");
        var sales = company.Sales;
        var supplier = await sales.SupplierAsync();
        await sales.BoughtAsync(company.Shop, company.Product, supplier, "100.00", Text(Today.AddDays(-9)));
        await sales.VatStatusAsync(Text(Today.AddDays(-7)), isPayer: true);
        await sales.VatStatusAsync(Text(Today.AddDays(-3)), isPayer: false);

        await RefusedAsync(
            sales.PaySupplierAsync(supplier, "10.00", "100.00", date: Text(Today.AddDays(-5))), HttpStatusCode.Conflict, "payments.supplier_debts_vat_payer");
        await sales.PaidSupplierAsync(supplier, "10.00", "100.00");
    }

    [Fact]
    public async Task A_supplier_out_of_use_is_paid_what_is_owed_but_gets_no_opening_debt()
    {
        await using var company = await BuyerAsync("pay-inactive");
        var sales = company.Sales;
        var (supplier, customer) = (await sales.SupplierAsync(), await sales.PartyAsync("customer", "Only a customer"));
        await sales.BoughtAsync(company.Shop, company.Product, supplier, "100.00");
        await using (var owner = await OwnerAsync())
        {
            await TestDatabase.ExecuteAsync(owner, $"UPDATE parties.parties SET is_active = false WHERE id = '{supplier}'", Ct);
        }

        await sales.PaidSupplierAsync(supplier, "100.00", "100.00");

        var fine = await sales.SupplierAsync("Fine MMC");
        foreach (var (wrong, status, code) in new[]
                 {
                     (supplier, HttpStatusCode.Conflict, "payments.supplier_not_allowed"),
                     (customer, HttpStatusCode.Conflict, "payments.supplier_not_allowed"),
                     (Guid.CreateVersion7(), HttpStatusCode.NotFound, "payments.supplier_not_found"),
                     (fine, HttpStatusCode.Conflict, "payments.supplier_debt_exists"),
                 })
        {
            var problem = await ProblemAsync(sales.OweAsync((fine, "10.00"), (wrong, "10.00")), status, code);
            Assert.Equal(2, problem.GetProperty("line").GetInt32());
        }

        // Several wrong lines are named in one answer, the amount of one with the supplier of another.
        var many = await ProblemAsync(
            sales.OweAsync((fine, "0.00"), (supplier, "10.00"), (Guid.CreateVersion7(), "10.00")),
            HttpStatusCode.BadRequest,
            "payments.amount_invalid");
        Assert.Equal(
            ["1 amount payments.amount_invalid", "2 supplierId payments.supplier_not_allowed", "3 supplierId payments.supplier_not_found"],
            many.GetProperty("lineFaults").EnumerateArray().Select(fault =>
                $"{fault.GetProperty("line").GetInt32()} {fault.GetProperty("field").GetString()} {fault.GetProperty("code").GetString()}"));
        Assert.Equal(
            ["/lines/0/amount", "/lines/1/supplierId", "/lines/2/supplierId"],
            many.GetProperty("errors").EnumerateObject().Select(pointer => pointer.Name));

        // One refused line leaves the others unwritten too.
        Assert.Empty(await OpeningsAsync(company));
    }

    [Fact]
    public async Task An_opening_debt_a_payment_went_to_is_undone_only_after_that_payment()
    {
        await using var company = await BuyerAsync("owe-undo");
        var sales = company.Sales;
        var supplier = await sales.SupplierAsync();
        var debt = await sales.OwedBeforeAsync(supplier, "100.00");
        await sales.BoughtAsync(company.Shop, company.Product, supplier, "1000.00", Text(Today.AddDays(-2)));
        var payment = await sales.PaidSupplierAsync(supplier, "500.00", "1100.00");
        await RefusedAsync(sales.OweAsync((supplier, "1.00")), HttpStatusCode.Conflict, "payments.supplier_debt_exists");

        // The receipt alone would cover the payment, but the payment closed this debt first.
        await RefusedAsync(sales.UndoOwedAsync(debt), HttpStatusCode.Conflict, "payments.supplier_debt_paid");

        await sales.MoveUndoneAsync(SupplierPayments, payment);
        var undo = await sales.OwedUndoneAsync(debt);
        Assert.Equal(["1000.00", "receipt 1000.00 0.00 1000.00"], await sales.DebtAsync(supplier));
        await RefusedAsync(sales.UndoOwedAsync(debt), HttpStatusCode.Conflict, "payments.already_reversed");
        await RefusedAsync(sales.UndoOwedAsync(undo), HttpStatusCode.UnprocessableEntity, "payments.not_reversible");
        await RefusedAsync(sales.UndoOwedAsync(Guid.CreateVersion7()), HttpStatusCode.NotFound, "payments.supplier_debt_not_found");
        await RefusedAsync(sales.UndoOwedAsync(debt, reason: " "), HttpStatusCode.BadRequest, "payments.reason_invalid");

        await sales.OwedBeforeAsync(supplier, "70.00");
        var row = Assert.Single(await OpeningsAsync(company));
        Assert.Equal(
            ("70.00", Text(Today.AddDays(-10)), "posted"),
            (row.GetProperty("amount").GetString(), row.GetProperty("entryDate").GetString(), row.GetProperty("books").GetString()));
    }

    [Fact]
    public async Task The_list_of_opening_debts_says_what_is_paid_and_left_of_each()
    {
        await using var company = await BuyerAsync("owe-paid");
        var sales = company.Sales;
        var (alfa, beta) = (await sales.SupplierAsync(), await sales.SupplierAsync("Beta MMC"));
        await sales.OwedBeforeAsync(alfa, "100.00");
        await sales.OwedBeforeAsync(beta, "40.00");
        await sales.BoughtAsync(company.Shop, company.Product, alfa, "1000.00", Text(Today.AddDays(-2)));
        Assert.Equal(["100.00 0.00 100.00", "40.00 0.00 40.00"], await PaidAndLeftAsync(company));

        var part = await sales.PaidSupplierAsync(alfa, "30.00", "1100.00");
        Assert.Equal(["100.00 30.00 70.00", "40.00 0.00 40.00"], await PaidAndLeftAsync(company));

        // More than what is left of the opening debt: the rest went to the receipt, and the debt is paid, not overpaid.
        var rest = await sales.PaidSupplierAsync(alfa, "500.00", "1070.00");
        Assert.Equal(["100.00 100.00 0.00", "40.00 0.00 40.00"], await PaidAndLeftAsync(company));

        await sales.MoveUndoneAsync(SupplierPayments, rest);
        await sales.MoveUndoneAsync(SupplierPayments, part);
        Assert.Equal(["100.00 0.00 100.00", "40.00 0.00 40.00"], await PaidAndLeftAsync(company));
    }

    private static async Task<string[]> PaidAndLeftAsync(RefundCompany company) =>
        [.. (await OpeningsAsync(company)).Select(row => string.Join(
            ' ', row.GetProperty("amount").GetString(), row.GetProperty("paid").GetString(), row.GetProperty("remaining").GetString()))];

    [Fact]
    public async Task Opening_debts_need_the_start_date_an_open_period_and_an_amount_and_hold_the_date()
    {
        await using var company = await OpenAsync(host, "owe-start");
        var sales = company.Sales;
        await sales.StopVatAsync("2026-01-01");
        var supplier = await sales.SupplierAsync();
        await sales.UnmapAsync("opening_balance");
        await RefusedAsync(sales.OweAsync((supplier, "10.00")), HttpStatusCode.Conflict, "ledger.role_unmapped");
        await sales.MapOpeningsAsync();
        await RefusedAsync(sales.OweAsync((supplier, "10.00")), HttpStatusCode.Conflict, "payments.start_date_missing");
        await sales.StartedAsync(Today.AddDays(-3));
        await RefusedAsync(sales.OweAsync(), HttpStatusCode.BadRequest, "payments.supplier_debt_lines_invalid");
        await RefusedAsync(sales.OweAsync((supplier, "0.00")), HttpStatusCode.BadRequest, "payments.amount_invalid");

        var debt = await sales.OwedBeforeAsync(supplier, "10.00");
        await RefusedAsync(sales.StartAsync(Today.AddDays(-4)), HttpStatusCode.Conflict, "payments.start_date_in_use");
        await CloseAsync(sales, Today.AddDays(-3));
        await RefusedAsync(sales.UndoOwedAsync(debt), HttpStatusCode.BadRequest, "identity.period_closed");
        await RefusedAsync(sales.OweAsync((await sales.SupplierAsync("Beta MMC"), "10.00")), HttpStatusCode.BadRequest, "identity.period_closed");

        await CloseAsync(sales, Today.AddDays(-9));
        await sales.OwedUndoneAsync(debt);
        await sales.StartedAsync(Today.AddDays(-4));
    }

    [Fact]
    public async Task An_accountant_pays_but_does_not_write_opening_debts_and_a_seller_does_nothing_here()
    {
        await using var company = await BuyerAsync("pay-rights");
        var sales = company.Sales;
        var supplier = await sales.SupplierAsync();
        var debt = await sales.OwedBeforeAsync(supplier, "100.00");
        var payment = await sales.PaidSupplierAsync(supplier, "10.00", "100.00");
        var (accountant, _) = await company.MemberAsync("pay-accountant", "Accountant");
        var (seller, _) = await company.MemberAsync("pay-seller", "Sales");
        var pay = PaymentBody(supplier, "10.00", "90.00", Text(Today));
        var undo = new { date = Text(Today), reason = "Typed twice" };

        foreach (var path in new[] { Payables, $"{Payables}/{supplier}", SupplierPayments, OpeningDebts })
        {
            Assert.Equal((path, HttpStatusCode.OK), (path, (await accountant.GetAsync(path, Ct)).StatusCode));
            Assert.Equal((path, HttpStatusCode.Forbidden), (path, (await seller.GetAsync(path, Ct)).StatusCode));
        }

        foreach (var (path, body) in new (string, object)[]
                 {
                     (SupplierPayments, pay), ($"{SupplierPayments}/{payment}/reverse", undo),
                     (OpeningDebts, OpeningDebtsBody((supplier, "1.00"))), ($"{OpeningDebts}/{debt}/reverse", undo),
                 })
        {
            Assert.Equal((path, HttpStatusCode.Forbidden), (path, (await SendAsync(seller, path, body)).StatusCode));
            if (path.StartsWith(OpeningDebts, StringComparison.Ordinal))
            {
                Assert.Equal((path, HttpStatusCode.Forbidden), (path, (await SendAsync(accountant, path, body)).StatusCode));
            }
        }

        await CreatedAsync(SendAsync(accountant, SupplierPayments, pay));
        await CreatedAsync(SendAsync(accountant, $"{SupplierPayments}/{payment}/reverse", undo));
        Assert.Equal(["90.00", "opening 100.00 10.00 90.00"], await sales.DebtAsync(supplier));
    }

    [Fact]
    public async Task What_the_company_owes_is_what_the_books_say_after_every_step()
    {
        await using var company = await BuyerAsync("pay-books");
        var sales = company.Sales;
        var supplier = await sales.SupplierAsync();
        await sales.BoughtAsync(company.Shop, company.Product, supplier, "250.00", Text(Today.AddDays(-3)));
        await sales.TrackedAsync(async () =>
        {
            // The sale is dated ten days back, so it comes before the count: goods counted since cannot leave on an earlier date.
            await company.CreditAsync(await company.InvoiceAsync(), 2, Today);
            var count = await CreatedAsync(sales.PostJsonAsync(
                "/api/inventory/counts", new { warehouseId = company.Shop, lines = new[] { new { productId = company.Product, countedQuantity = "90" } } }));
            var posted = await sales.PostJsonAsync($"/api/inventory/counts/{count.GetProperty("id").GetGuid()}/post", new { });
            Assert.True(posted.StatusCode == HttpStatusCode.OK, await posted.Content.ReadAsStringAsync(Ct));
        });
        await sales.AssertOwedAsBookedAsync("1250.00");

        var debt = await sales.OwedBeforeAsync(supplier, "40.00");
        await sales.AssertOwedAsBookedAsync("1290.00");
        var payment = await sales.PaidSupplierAsync(supplier, "100.00", "290.00", "cash", company.Shop);
        await sales.AssertOwedAsBookedAsync("1190.00");
        await sales.MoveUndoneAsync(SupplierPayments, payment);
        await sales.OwedUndoneAsync(debt);
        await sales.AssertOwedAsBookedAsync("1250.00");
    }

    /// <summary>A company that is not a VAT payer and started keeping money here ten days ago.</summary>
    private async Task<RefundCompany> BuyerAsync(string prefix)
    {
        var company = await OpenAsync(host, prefix);
        await company.Sales.StopVatAsync("2026-01-01");
        await company.Sales.MapOpeningsAsync();
        await company.Sales.StartedAsync(Today.AddDays(-10));
        return company;
    }

    /// <summary>
    /// Two equal calls, the second sent while the first stands before its write: the refusal's code of each, or null when it was written.
    /// </summary>
    private async Task<string?[]> AtOnceAsync(string table, Func<Task<HttpResponseMessage>> call)
    {
        await using var gate = await OwnerAsync();
        await using var held = await gate.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(gate, $"LOCK TABLE {table} IN SHARE MODE", Ct);
        var first = AnswerAsync();
        var firstPid = await BlockedByAsync(gate.ProcessID, first);
        var second = AnswerAsync();
        await BlockedByAsync(firstPid, second);
        await held.RollbackAsync(Ct);
        return [await first.WaitAsync(TestTimeouts.Default, Ct), await second.WaitAsync(TestTimeouts.Default, Ct)];

        async Task<string?> AnswerAsync()
        {
            var response = await call();
            return response.StatusCode == HttpStatusCode.Created ? null : await SalesHarness.CodeOf(response);
        }
    }

    /// <summary>The backend that waits for <paramref name="holderPid"/>; fails at once when <paramref name="work"/> ends without waiting.</summary>
    private async Task<int> BlockedByAsync(int holderPid, Task work)
    {
        await using var observer = await OwnerAsync();
        var waiting = await Eventually.UntilAsync(
            async ct =>
            {
                var pids = await TestDatabase.StringsAsync(
                    observer,
                    $"SELECT pid::text FROM pg_stat_activity WHERE datname = current_database() AND {holderPid} = ANY(pg_blocking_pids(pid))",
                    ct);
                if (pids.Count == 0 && work.IsCompleted)
                {
                    await work;
                    Assert.Fail($"The call finished without waiting for backend {holderPid}.");
                }

                return pids;
            },
            pids => pids.Count > 0,
            $"a call waiting for backend {holderPid}",
            Ct);
        return int.Parse(Assert.Single(waiting), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<decimal?[]> PaidPartsAsync(SalesHarness company, params (Guid Supplier, Guid Receipt)[] receipts)
    {
        await using var scope = company.Handler.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = company.Tenant;
        var debts = scope.ServiceProvider.GetRequiredService<ISupplierDebtQuery>();
        var parts = new List<decimal?>();
        foreach (var (supplier, receipt) in receipts)
        {
            parts.Add(await debts.PaidPartOfReceiptAsync(supplier, receipt, Ct));
        }

        return [.. parts];
    }

    /// <summary>What left the till to suppliers today, and what is in it now.</summary>
    private static async Task<(string?, string?)> TillAsync(RefundCompany company)
    {
        var day = await company.ReadAsync($"/api/payments/tills/today?warehouseId={company.Shop}");
        return (day.GetProperty("supplierPayments").GetString(), day.GetProperty("now").GetString());
    }

    private static async Task<List<JsonElement>> ListAsync(RefundCompany company, string query = "") =>
        [.. Rows(await company.ReadAsync(SupplierPayments + query))];

    private static async Task<List<JsonElement>> OpeningsAsync(RefundCompany company) => [.. Rows(await company.ReadAsync(OpeningDebts))];

    private static JsonElement.ArrayEnumerator Rows(JsonElement list) =>
        (list.ValueKind == JsonValueKind.Array ? list : list.GetProperty("rows")).EnumerateArray();

    private static async Task CloseAsync(SalesHarness company, DateOnly until) => Assert.Equal(
        HttpStatusCode.NoContent,
        (await company.PutJsonAsync("/api/identity/company/closed-until", new { closedUntil = Text(until) })).StatusCode);

    private Task<NpgsqlConnection> OwnerAsync() => TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
}
