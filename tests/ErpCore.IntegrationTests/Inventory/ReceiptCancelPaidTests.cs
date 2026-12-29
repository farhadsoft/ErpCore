using System.Net;
using System.Text.Json;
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
