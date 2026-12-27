using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;
using static ErpCore.IntegrationTests.Payments.RefundCompany;
using static ErpCore.IntegrationTests.Payments.SupplierPaymentCalls;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>Payments and opening debts to suppliers in the books. The Azerbaijani chart: 221 cash, 223 bank, 531 suppliers, 000 opening balances.</summary>
public sealed class SupplierPaymentLedgerTests(PostgresFixture postgres, RefundHost host) : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private const string PaymentText = "Təchizatçıya ödəniş TO/{0}/0001";

    private const string OpeningText = "Təchizatçıya ilkin borc";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await host.EnsureStartedAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Theory]
    [InlineData("cash", "221")]
    [InlineData("bank", "223")]
    public async Task A_payment_lowers_the_debt_and_the_money_and_its_undo_swaps_the_sides(string method, string account)
    {
        await using var company = await AzerbaijaniAsync();
        var (shop, _, supplier) = await OwedAsync(company);
        var text = PaymentText.Replace("{0}", company.Today[..4], StringComparison.Ordinal);

        var row = await company.PaidSupplierAsync(supplier, "12.30", "100.00", method, method == "cash" ? shop : null);
        Assert.Equal([$"531 12.30 {text}", $"{account} -12.30 {text}"], await BookedAsync(company, "payments.supplier_payment", row));

        var undo = await company.MoveUndoneAsync(SupplierPayments, row);
        Assert.Equal(
            [$"{account} 12.30 Storno: {text}", $"531 -12.30 Storno: {text}"], await BookedAsync(company, "payments.supplier_payment_reversal", undo));
    }

    [Fact]
    public async Task An_opening_debt_is_booked_on_the_start_date_and_its_undo_too()
    {
        await using var company = await AzerbaijaniAsync();
        var debt = await company.OwedBeforeAsync(await company.SupplierAsync(), "40.00");
        Assert.Equal([$"000 40.00 {OpeningText}", $"531 -40.00 {OpeningText}"], await BookedAsync(company, "payments.opening_payable", debt));

        var undo = await company.OwedUndoneAsync(debt);

        Assert.Equal(
            [$"531 40.00 Storno: {OpeningText}", $"000 -40.00 Storno: {OpeningText}"], await BookedAsync(company, "payments.opening_payable_reversal", undo));
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(
            [company.TodayPlus(-10)],
            await TestDatabase.StringsAsync(
                owner, $"SELECT DISTINCT date::text FROM ledger.journal_entries WHERE source_event_id IN ('{debt}', '{undo}')", Ct));
    }

    [Fact]
    public async Task A_payment_the_ledger_refused_waits_and_is_booked_once_by_its_retry()
    {
        await using var company = await AzerbaijaniAsync();
        var (_, _, supplier) = await OwedAsync(company);
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            await TestDatabase.ExecuteAsync(owner, $"DELETE FROM ledger.account_roles WHERE tenant_id = '{company.Tenant.Value}' AND role = 'bank'", Ct);
        }

        var row = await company.PaidSupplierAsync(supplier, "12.30", "100.00");
        Assert.Empty(await BookedAsync(company, "payments.supplier_payment", row));
        var listed = Assert.Single((await company.Client.GetFromJsonAsync<JsonElement>(SupplierPayments, Ct)).GetProperty("rows").EnumerateArray());
        Assert.Equal("failed", listed.GetProperty("books").GetString());
        await RefusedAsync(company.UndoMoveAsync(SupplierPayments, row), HttpStatusCode.Conflict, "payments.original_not_booked");

        var mapped = await company.PutJsonAsync("/api/ledger/roles/bank", new { accountCode = "223" });
        Assert.True(mapped.StatusCode == HttpStatusCode.OK, await mapped.Content.ReadAsStringAsync(Ct));
        var failure = Assert.Single(await FailuresAsync(company));
        await RetriedAsync(company, failure);

        Assert.Equal(2, (await BookedAsync(company, "payments.supplier_payment", row)).Count);
        Assert.Empty(await FailuresAsync(company));
        await CreatedAsync(company.UndoMoveAsync(SupplierPayments, row));
    }

    /// <summary>The routes never send an undo before its original is booked, so the test sends the events itself, the undo first.</summary>
    [Theory]
    [InlineData("payments.supplier_payment", "531", "221")]
    [InlineData("payments.opening_payable", "000", "531")]
    public async Task An_undo_the_ledger_refused_is_booked_by_its_retry(string sourceType, string debit, string credit)
    {
        await using var company = await AzerbaijaniAsync();
        await OwedAsync(company);
        var (made, undone, supplier, amount) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), new Money(12.30m, new Currency("AZN")));
        (object Original, object Undo) = sourceType == "payments.supplier_payment"
            ? ((object)new SupplierPaid(made, company.Tenant, supplier, "TO/1", Today, "cash", amount, null),
                (object)new SupplierPaymentReversed(undone, company.Tenant, made, supplier, Today, "cash", amount, null))
            : (new SupplierOpeningDebtRecorded(made, company.Tenant, supplier, Today, amount, null),
                new SupplierOpeningDebtReversed(undone, company.Tenant, made, Today, amount, null));
        await HandleAsync(Undo);
        var failure = Assert.Single(await FailuresAsync(company));
        Assert.Equal(
            ($"{sourceType}_reversal", "ledger.original_not_booked"),
            (failure.GetProperty("sourceType").GetString(), failure.GetProperty("errorCode").GetString()));
        await HandleAsync(Original);

        await RetriedAsync(company, failure);

        Assert.Equal([$"{debit} 12.30", $"{credit} -12.30"], Accounts(await BookedAsync(company, sourceType, made)));
        Assert.Equal([$"{credit} 12.30", $"{debit} -12.30"], Accounts(await BookedAsync(company, $"{sourceType}_reversal", undone)));

        async Task HandleAsync(object message)
        {
            await using var scope = company.Handler.Factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(message, Ct);
        }

        static IEnumerable<string> Accounts(List<string> lines) => lines.Select(line => string.Join(' ', line.Split(' ').Take(2)));
    }

    [Fact]
    public async Task Opening_stock_is_owed_to_nobody()
    {
        await using var company = await AzerbaijaniAsync();
        var (shop, _, supplier) = await OwedAsync(company);
        var opened = await company.CreateProductAsync("P-2", vatRate: "18");
        await company.TrackedAsync(() => CreatedAsync(company.PostJsonAsync(
            "/api/inventory/opening-stock",
            new { warehouseId = shop, asOf = company.TodayPlus(-10), lines = new[] { new { productId = opened, quantity = "7", unitCost = "3.00" } } })));

        await company.AssertOwedAsBookedAsync("100.00");
        await company.PaidSupplierAsync(supplier, "30.00", "100.00");
        await company.AssertOwedAsBookedAsync("70.00");
    }

    /// <summary>Reversed by hand, a receipt would stay owed to the supplier here and be gone from the books.</summary>
    [Fact]
    public async Task The_journal_undoes_neither_a_receipt_nor_a_payment_nor_an_opening_debt_by_hand()
    {
        await using var company = await AzerbaijaniAsync();
        var (_, _, supplier) = await OwedAsync(company);
        await company.PaidSupplierAsync(supplier, "10.00", "100.00");
        await company.OwedBeforeAsync(supplier, "40.00");
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);

        foreach (var (sourceType, code) in new[]
                 {
                     ("inventory.movement", "ledger.stock_entry_not_reversible"),
                     ("payments.supplier_payment", "ledger.reverse_payment_instead"),
                     ("payments.opening_payable", "ledger.reverse_payment_instead"),
                 })
        {
            var entry = Assert.Single(await TestDatabase.StringsAsync(
                owner, $"SELECT id::text FROM ledger.journal_entries WHERE tenant_id = '{company.Tenant.Value}' AND source_type = '{sourceType}'", Ct));
            await RefusedAsync(
                company.PostJsonAsync($"/api/ledger/entries/{entry}/reverse", new { date = company.Today }), HttpStatusCode.Conflict, code);
        }

        Assert.Equal(
            3L, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM ledger.journal_entries WHERE tenant_id = '{company.Tenant.Value}'", Ct));
    }

    /// <summary>An Azerbaijani company that is not a VAT payer and started keeping money here ten days ago.</summary>
    private async Task<SalesHarness> AzerbaijaniAsync()
    {
        var company = SalesHarness.OnHost(host.Harness, "pay-az", "AZ", "AZN", taxId: "1400057421");
        await company.InitializeAsync();
        await company.StopVatAsync("2026-01-01");
        await company.StartedAsync(DateOnly.ParseExact(company.TodayPlus(-10), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        return company;
    }

    /// <summary>A supplier owed 100.00 for goods received today.</summary>
    private static async Task<(Guid Shop, Guid Product, Guid Supplier)> OwedAsync(SalesHarness company)
    {
        var (shop, product, supplier) = (await company.CreateWarehouseAsync(), await company.CreateProductAsync(vatRate: "18"), await company.SupplierAsync());
        await company.BoughtAsync(shop, product, supplier, "100.00");
        return (shop, product, supplier);
    }

    private static async Task<List<JsonElement>> FailuresAsync(SalesHarness company) =>
        [.. (await company.Client.GetFromJsonAsync<JsonElement>("/api/ledger/posting-failures", Ct)).EnumerateArray()];

    private static async Task RetriedAsync(SalesHarness company, JsonElement failure)
    {
        var retried = await company.PostJsonAsync($"/api/ledger/posting-failures/{failure.GetProperty("id").GetGuid()}/retry", new { });
        Assert.True(retried.StatusCode == HttpStatusCode.OK, await retried.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>The lines of what a source posted, the debit first: account, debit less credit, text.</summary>
    private async Task<List<string>> BookedAsync(SalesHarness company, string sourceType, Guid source)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.StringsAsync(
            owner,
            $"""
             SELECT l.account_code || ' ' || (l.debit - l.credit)::text || ' ' || e.description
               FROM ledger.journal_lines l JOIN ledger.journal_entries e ON e.id = l.entry_id
              WHERE e.tenant_id = '{company.Tenant.Value}' AND e.source_type = '{sourceType}' AND e.source_event_id = '{source}'
              ORDER BY l.debit DESC
             """,
            Ct);
    }
}
