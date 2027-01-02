using System.Net;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Payments;
using ErpCore.IntegrationTests.Sales;
using static ErpCore.IntegrationTests.Payments.SupplierPaymentCalls;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>A receipt whose debt was paid, at least in part, is not cancelled (R5); the unpaid one of the same supplier is.</summary>
public sealed class ReceiptCancelPaidTests(PostgresFixture postgres, RefundHost host) : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await host.EnsureStartedAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task The_paid_receipt_is_refused_and_the_unpaid_one_of_the_same_supplier_is_cancelled()
    {
        await using var company = SalesHarness.OnHost(host.Harness, "cancel-paid", "AZ", "AZN", taxId: "1400057421");
        await company.InitializeAsync();
        await company.StopVatAsync("2026-01-01");
        await company.StartedAsync(DateOnly.ParseExact(company.TodayPlus(-10), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        var (shop, product, supplier) = (await company.CreateWarehouseAsync(), await company.CreateProductAsync(vatRate: "18"), await company.SupplierAsync());
        var first = await company.BoughtAsync(shop, product, supplier, "60.00", company.TodayPlus(-2));
        var second = await company.BoughtAsync(shop, product, supplier, "40.00", company.TodayPlus(-1));
        await company.PaidSupplierAsync(supplier, "60.00", "100.00");

        var refused = await company.PostJsonAsync($"/api/inventory/receipts/{first}/cancel", new { reason = "Wrong supplier" });
        var body = await refused.Content.ReadAsStringAsync(Ct);
        Assert.True(refused.StatusCode == HttpStatusCode.Conflict, $"{(int)refused.StatusCode} {body}");
        Assert.Equal("inventory.cancel_paid", JsonDocument.Parse(body).RootElement.GetProperty("code").GetString());

        // A receipt that cost nothing is still in the supplier's list with nothing paid on it, so it cancels.
        var free = await company.BoughtAsync(shop, product, supplier, "0.00", company.TodayPlus(-1));
        var freed = await company.PostJsonAsync($"/api/inventory/receipts/{free}/cancel", new { reason = "Wrong supplier" });
        Assert.True(freed.StatusCode == HttpStatusCode.OK, await freed.Content.ReadAsStringAsync(Ct));

        var cancelled = await company.PostJsonAsync($"/api/inventory/receipts/{second}/cancel", new { reason = "Wrong supplier" });
        Assert.True(cancelled.StatusCode == HttpStatusCode.OK, await cancelled.Content.ReadAsStringAsync(Ct));

        // Its row in the journal keeps the sum it was posted with; the page leaves it out of the total.
        var journal = JsonDocument.Parse(await company.Client.GetStringAsync("/api/inventory/documents?kind=receipt", Ct)).RootElement;
        var row = journal.GetProperty("items").EnumerateArray().Single(item => item.GetProperty("id").GetGuid() == second);
        Assert.Equal("40.00", row.GetProperty("totalCost").GetProperty("amount").GetString());
        Assert.NotEqual(JsonValueKind.Null, row.GetProperty("cancelledAt").ValueKind);
    }

    [Fact]
    public async Task The_refusal_names_the_payments_to_reverse_without_amounts_and_once_they_are_reversed_the_receipt_is_cancelled()
    {
        await using var company = SalesHarness.OnHost(host.Harness, "cancel-names", "AZ", "AZN", taxId: "1400057421");
        await company.InitializeAsync();
        await company.StopVatAsync("2026-01-01");
        await company.StartedAsync(DateOnly.ParseExact(company.TodayPlus(-10), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        var (shop, product, supplier) = (await company.CreateWarehouseAsync(), await company.CreateProductAsync(vatRate: "18"), await company.SupplierAsync());
        var first = await company.BoughtAsync(shop, product, supplier, "60.00", company.TodayPlus(-3));
        var second = await company.BoughtAsync(shop, product, supplier, "40.00", company.TodayPlus(-3));

        // Another supplier's payment and one already taken back stand on the newest day, and neither is named.
        var other = await company.SupplierAsync("Beta MMC");
        await company.BoughtAsync(shop, product, other, "5.00", company.TodayPlus(-3));
        await company.PaidSupplierAsync(other, "5.00", "5.00");
        var oldest = await company.PaidSupplierAsync(supplier, "50.00", "100.00", date: company.TodayPlus(-2));
        var middle = await company.PaidSupplierAsync(supplier, "15.00", "50.00", date: company.TodayPlus(-1));
        var newest = await company.PaidSupplierAsync(supplier, "20.00", "35.00", date: company.TodayPlus(-1));
        await UndoneAsync(company, await company.PaidSupplierAsync(supplier, "1.00", "15.00"));

        // 85 is paid and the older receipt takes 60: the newest payment alone leaves 65, so the one before it is named too.
        var refused = await ProblemAsync(CancelAsync(company.Client, second), HttpStatusCode.Conflict, "inventory.cancel_paid");
        var payments = refused.GetProperty("payments").EnumerateArray().ToList();
        Assert.Equal([newest, middle], payments.Select(payment => payment.GetProperty("id").GetGuid()));
        Assert.Equal(2, refused.GetProperty("paymentCount").GetInt32());
        Assert.All(payments, payment =>
        {
            Assert.Equal(["id", "number", "date"], payment.EnumerateObject().Select(fact => fact.Name));
            Assert.Equal(company.TodayPlus(-1), payment.GetProperty("date").GetString());
        });
        var listed = JsonDocument.Parse(await company.Client.GetStringAsync(SupplierPayments, Ct)).RootElement.GetProperty("rows").EnumerateArray()
            .ToDictionary(row => row.GetProperty("id").GetGuid(), row => row.GetProperty("number").GetString());
        Assert.Equal([listed[newest], listed[middle]], payments.Select(payment => payment.GetProperty("number").GetString()));

        // Every payment reaches the older receipt.
        var all = await ProblemAsync(CancelAsync(company.Client, first), HttpStatusCode.Conflict, "inventory.cancel_paid");
        Assert.Equal([newest, middle, oldest], all.GetProperty("payments").EnumerateArray().Select(payment => payment.GetProperty("id").GetGuid()));

        await UndoneAsync(company, newest);
        await UndoneAsync(company, middle);
        var cancelled = await CancelAsync(company.Client, second);
        Assert.True(cancelled.StatusCode == HttpStatusCode.OK, await cancelled.Content.ReadAsStringAsync(Ct));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Only_a_member_who_may_open_the_payments_to_suppliers_is_told_which_one(bool mayOpen)
    {
        await using var company = SalesHarness.OnHost(host.Harness, mayOpen ? "cancel-may" : "cancel-maynot", "AZ", "AZN", taxId: "1400057421");
        await company.InitializeAsync();
        await company.StopVatAsync("2026-01-01");
        await company.StartedAsync(DateOnly.ParseExact(company.TodayPlus(-10), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        var (shop, product, supplier) = (await company.CreateWarehouseAsync(), await company.CreateProductAsync(vatRate: "18"), await company.SupplierAsync());
        var receipt = await company.BoughtAsync(shop, product, supplier, "60.00", company.TodayPlus(-2));
        var payment = await company.PaidSupplierAsync(supplier, "60.00", "60.00");
        var member = await LocationScopeSetup.MemberAsync(host.Harness, company.Client, "Sales");
        string[] rights = ["inventory.receipt.cancel", .. mayOpen ? ["payments.out"] : Array.Empty<string>()];
        await LocationScopeSetup.GrantAsync(host.Harness, company.Client, member.Email, rights, "Sales");

        var refused = await ProblemAsync(CancelAsync(member.Browser, receipt), HttpStatusCode.Conflict, "inventory.cancel_paid");

        Assert.Equal(mayOpen, refused.TryGetProperty("payments", out var payments));
        Assert.Equal(mayOpen, refused.TryGetProperty("paymentCount", out _));
        if (mayOpen)
        {
            Assert.Equal(payment, Assert.Single(payments.EnumerateArray()).GetProperty("id").GetGuid());
        }
        else
        {
            Assert.DoesNotContain("TO/", refused.GetRawText(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task The_refusal_names_at_most_twenty_payments_and_counts_them_all()
    {
        await using var company = SalesHarness.OnHost(host.Harness, "cancel-many", "AZ", "AZN", taxId: "1400057421");
        await company.InitializeAsync();
        await company.StopVatAsync("2026-01-01");
        await company.StartedAsync(DateOnly.ParseExact(company.TodayPlus(-10), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        var (shop, product, supplier) = (await company.CreateWarehouseAsync(), await company.CreateProductAsync(vatRate: "18"), await company.SupplierAsync());
        var receipt = await company.BoughtAsync(shop, product, supplier, "21.00", company.TodayPlus(-2));
        var paid = new List<Guid>();
        for (var owed = 21; owed > 0; owed--)
        {
            paid.Add(await company.PaidSupplierAsync(supplier, "1.00", $"{owed}.00"));
        }

        var refused = await ProblemAsync(CancelAsync(company.Client, receipt), HttpStatusCode.Conflict, "inventory.cancel_paid");

        // The oldest is the one left out.
        Assert.Equal(
            paid.Skip(1).Reverse(),
            refused.GetProperty("payments").EnumerateArray().Select(payment => payment.GetProperty("id").GetGuid()));
        Assert.Equal(21, refused.GetProperty("paymentCount").GetInt32());
        Assert.EndsWith(" and 1 more.", refused.GetProperty("title").GetString(), StringComparison.Ordinal);
    }

    private static Task<HttpResponseMessage> CancelAsync(HttpClient browser, Guid receipt) =>
        SendAsync(browser, $"/api/inventory/receipts/{receipt}/cancel", new { reason = "Wrong supplier" });

    private static Task<Guid> UndoneAsync(SalesHarness company, Guid payment) => MoneyMoveCalls.BookedAsync(
        company,
        () => SendAsync(company.Client, $"{SupplierPayments}/{payment}/reverse", new { date = company.Today, reason = "Typed wrong" }));

    [Fact]
    public async Task Right_after_the_cancel_the_receipt_is_gone_from_what_the_supplier_is_owed_and_a_payment_on_it_is_refused()
    {
        await using var company = SalesHarness.OnHost(host.Harness, "cancel-owed", "AZ", "AZN", taxId: "1400057421");
        await company.InitializeAsync();
        await company.StopVatAsync("2026-01-01");
        await company.StartedAsync(DateOnly.ParseExact(company.TodayPlus(-10), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        var (shop, product, supplier) = (await company.CreateWarehouseAsync(), await company.CreateProductAsync(vatRate: "18"), await company.SupplierAsync());
        var first = await company.BoughtAsync(shop, product, supplier, "60.00", company.TodayPlus(-2));
        await company.BoughtAsync(shop, product, supplier, "40.00", company.TodayPlus(-1));
        Assert.Equal("100.00", (await company.DebtAsync(supplier))[0]);

        // Not waited for: the ledger has not posted the cancel yet when the supplier's account is read.
        var cancelled = await company.PostJsonAsync($"/api/inventory/receipts/{first}/cancel", new { reason = "Wrong supplier" });
        Assert.True(cancelled.StatusCode == HttpStatusCode.OK, await cancelled.Content.ReadAsStringAsync(Ct));

        var owed = await company.DebtAsync(supplier);
        Assert.Equal(2, owed.Length);
        Assert.Equal("40.00", owed[0]);
        await ProblemAsync(company.PaySupplierAsync(supplier, "100.00", "100.00"), HttpStatusCode.Conflict, "payments.debt_changed");
        await ProblemAsync(company.PaySupplierAsync(supplier, "40.01", "40.00"), HttpStatusCode.Conflict, "payments.exceeds_outstanding");
    }

    [Fact]
    public async Task A_cancel_and_a_payment_of_the_same_debt_at_the_same_time_let_exactly_one_win()
    {
        await using var company = SalesHarness.OnHost(host.Harness, "cancel-race", "AZ", "AZN", taxId: "1400057421");
        await company.InitializeAsync();
        await company.StopVatAsync("2026-01-01");
        await company.StartedAsync(DateOnly.ParseExact(company.TodayPlus(-10), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        var (shop, product) = (await company.CreateWarehouseAsync(), await company.CreateProductAsync(vatRate: "18"));

        // Several suppliers, each with one debt, so the two calls meet more than once.
        var rounds = new List<(Guid Supplier, Guid Receipt)>();
        for (var index = 0; index < 6; index++)
        {
            var supplier = await company.SupplierAsync($"Alfa {index}");
            rounds.Add((supplier, await company.BoughtAsync(shop, product, supplier, "100.00", company.TodayPlus(-1))));
        }

        var calls = rounds.Select(async round =>
        {
            await Task.Yield();
            var cancel = company.PostJsonAsync($"/api/inventory/receipts/{round.Receipt}/cancel", new { reason = "Wrong supplier" });
            var pay = company.PaySupplierAsync(round.Supplier, "100.00", "100.00");
            return (round.Supplier, Cancel: await cancel, Pay: await pay);
        }).ToList();
        var results = await Task.WhenAll(calls);

        foreach (var (supplier, cancel, pay) in results)
        {
            var cancelBody = await cancel.Content.ReadAsStringAsync(Ct);
            var payBody = await pay.Content.ReadAsStringAsync(Ct);
            var cancelWon = cancel.StatusCode == HttpStatusCode.OK;
            var payWon = pay.StatusCode == HttpStatusCode.Created || pay.StatusCode == HttpStatusCode.OK;
            Assert.True(cancelWon ^ payWon, $"cancel {(int)cancel.StatusCode} {cancelBody}; payment {(int)pay.StatusCode} {payBody}");
            if (cancelWon)
            {
                Assert.Equal(HttpStatusCode.Conflict, pay.StatusCode);
                Assert.Equal("0.00", (await company.DebtAsync(supplier))[0]);
            }
            else
            {
                Assert.Equal(HttpStatusCode.Conflict, cancel.StatusCode);
                Assert.Equal("inventory.cancel_paid", JsonDocument.Parse(cancelBody).RootElement.GetProperty("code").GetString());
            }
        }
    }
}
