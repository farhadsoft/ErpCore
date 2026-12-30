using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;
using static ErpCore.IntegrationTests.Payments.MoneyMoveCalls;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>Transfers and the owner's money in the books. The Azerbaijani chart: 221 cash, 223 bank, 002 the owner's money for now.</summary>
public sealed class MoneyMoveLedgerTests(PostgresFixture postgres, RefundHost host) : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await host.EnsureStartedAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Theory]
    [InlineData(true, "223", "221", "Pul köçürməsi PK/{0}/0001 (kassadan banka)")]
    [InlineData(false, "221", "223", "Pul köçürməsi PK/{0}/0001 (bankdan kassaya)")]
    public async Task A_transfer_to_or_from_the_bank_is_booked_and_its_undo_swaps_the_sides(bool toBank, string debit, string credit, string text)
    {
        await using var company = await AzerbaijaniAsync();
        var till = Place.Till(await company.CreateWarehouseAsync());
        text = text.Replace("{0}", company.Today[..4], StringComparison.Ordinal);

        var row = await company.MovedAsync(toBank ? till : Place.Bank, toBank ? Place.Bank : till, "12.30");
        Assert.Equal([$"{debit} 12.30 {text}", $"{credit} -12.30 {text}"], await BookedAsync(company, "payments.transfer", row));

        var undo = await company.MoveUndoneAsync(Transfers, row);
        Assert.Equal([$"{credit} 12.30 Storno: {text}", $"{debit} -12.30 Storno: {text}"], await BookedAsync(company, "payments.transfer_reversal", undo));
    }

    [Theory]
    [InlineData("in", "cash", "221", "002", "Sahibkar pul qoydu")]
    [InlineData("out", "cash", "002", "221", "Sahibkar pul götürdü")]
    [InlineData("in", "bank", "223", "002", "Sahibkar pul qoydu")]
    [InlineData("out", "bank", "002", "223", "Sahibkar pul götürdü")]
    public async Task The_owners_money_is_booked_against_an_account_of_its_own(string direction, string method, string debit, string credit, string text)
    {
        await using var company = await AzerbaijaniAsync();
        text = $"{text} SP/{company.Today[..4]}/0001";

        var row = await company.OwnerMovedAsync(direction, "12.30", method);
        Assert.Equal([$"{debit} 12.30 {text}", $"{credit} -12.30 {text}"], await BookedAsync(company, "payments.owner_money", row));

        var undo = await company.MoveUndoneAsync(OwnerMoney, row);
        Assert.Equal([$"{credit} 12.30 Storno: {text}", $"{debit} -12.30 Storno: {text}"], await BookedAsync(company, "payments.owner_money_reversal", undo));
    }

    [Fact]
    public async Task Cash_between_two_tills_leaves_no_entry_and_nothing_waits_for_one()
    {
        await using var company = await OpenAsync(host, "move-tills");
        var second = await company.Sales.CreateWarehouseAsync("SHOPB");
        var transfer = await company.Sales.MovedAsync(Place.Till(company.Shop), Place.Till(second), "20.00");
        await company.Sales.MoveUndoneAsync(Transfers, transfer);

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(
            0, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM ledger.journal_entries WHERE tenant_id = '{company.Sales.Tenant.Value}' AND source_type LIKE 'payments.%'", Ct));
        Assert.Empty((await company.ReadAsync("/api/ledger/posting-failures")).EnumerateArray());
        foreach (var query in new[] { "", $"?warehouseId={company.Shop}", $"?warehouseId={second}" })
        {
            var day = await company.ReadAsync($"/api/payments/tills/today{query}");
            Assert.Equal(0, day.GetProperty("waiting").GetProperty("count").GetInt32());
        }
    }

    [Fact]
    public async Task The_owners_money_waits_until_its_account_is_chosen_and_is_then_booked_once()
    {
        await using var company = await OpenAsync(host, "owner-retry");
        await company.Sales.UnmapAsync("owner_money");
        var row = await company.Sales.OwnerMovedAsync("out", "10.00", shop: company.Shop);
        Assert.Empty(await BookedAsync(company.Sales, "payments.owner_money", row));
        var waiting = (await company.ReadAsync($"/api/payments/tills/today?warehouseId={company.Shop}")).GetProperty("waiting");
        Assert.Equal((1, "-10.00"), (waiting.GetProperty("count").GetInt32(), waiting.GetProperty("amount").GetString()));
        Assert.Equal("failed", Assert.Single((await company.ReadAsync(OwnerMoney)).GetProperty("rows").EnumerateArray()).GetProperty("books").GetString());
        await RefusedAsync(company.Sales.UndoMoveAsync(OwnerMoney, row), HttpStatusCode.Conflict, "payments.original_not_booked");

        await company.Sales.MapOwnerMoneyAsync();
        await RetriedAsync(company);

        Assert.Equal(2, (await BookedAsync(company.Sales, "payments.owner_money", row)).Count);
        waiting = (await company.ReadAsync($"/api/payments/tills/today?warehouseId={company.Shop}")).GetProperty("waiting");
        Assert.Equal(0, waiting.GetProperty("count").GetInt32());
        await CreatedAsync(company.Sales.UndoMoveAsync(OwnerMoney, row));
    }

    [Theory]
    [InlineData(true, "-10.00")]
    [InlineData(false, "10.00")]
    public async Task A_transfer_the_ledger_refused_waits_in_the_till_it_touched_until_it_is_retried(bool toBank, string amount)
    {
        await using var company = await OpenAsync(host, "move-waiting");
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            await TestDatabase.ExecuteAsync(
                owner, $"DELETE FROM ledger.account_roles WHERE tenant_id = '{company.Sales.Tenant.Value}' AND role = 'bank'", Ct);
        }

        var till = Place.Till(company.Shop);
        var row = await company.Sales.MovedAsync(toBank ? till : Place.Bank, toBank ? Place.Bank : till);

        var waiting = (await company.ReadAsync($"/api/payments/tills/today?warehouseId={company.Shop}")).GetProperty("waiting");
        Assert.Equal((1, amount), (waiting.GetProperty("count").GetInt32(), waiting.GetProperty("amount").GetString()));

        var mapped = await company.Sales.PutJsonAsync("/api/ledger/roles/bank", new { accountCode = "120" });
        Assert.True(mapped.StatusCode == HttpStatusCode.OK, await mapped.Content.ReadAsStringAsync(Ct));
        await RetriedAsync(company);
        Assert.Equal(2, (await BookedAsync(company.Sales, "payments.transfer", row)).Count);
        waiting = (await company.ReadAsync($"/api/payments/tills/today?warehouseId={company.Shop}")).GetProperty("waiting");
        Assert.Equal(0, waiting.GetProperty("count").GetInt32());
    }

    /// <summary>The routes never send an undo before its original is booked, so the test sends the events itself, the undo first.</summary>
    [Theory]
    [InlineData("payments.transfer", "221", "223")]
    [InlineData("payments.owner_money", "221", "002")]
    public async Task An_undo_the_ledger_refused_is_booked_by_its_retry(string sourceType, string debit, string credit)
    {
        await using var company = await AzerbaijaniAsync();
        var (made, undone, amount) = (Guid.CreateVersion7(), Guid.CreateVersion7(), new Money(12.30m, new Currency("AZN")));
        (object Original, object Undo) = sourceType == "payments.transfer"
            ? ((object)new MoneyTransferred(made, company.Tenant, "PK/1", Today, "bank", "cash", amount, null),
                (object)new MoneyTransferReversed(undone, company.Tenant, made, Today, "bank", "cash", amount, null))
            : (new OwnerMoneyRecorded(made, company.Tenant, "SP/1", Today, true, "cash", amount, null),
                new OwnerMoneyReversed(undone, company.Tenant, made, Today, true, "cash", amount, null));
        await HandleAsync(Undo);
        var failure = Assert.Single((await company.Client.GetFromJsonAsync<JsonElement>("/api/ledger/posting-failures", Ct)).EnumerateArray());
        Assert.Equal(
            ($"{sourceType}_reversal", "ledger.original_not_booked"),
            (failure.GetProperty("sourceType").GetString(), failure.GetProperty("errorCode").GetString()));
        await HandleAsync(Original);

        var retried = await company.PostJsonAsync($"/api/ledger/posting-failures/{failure.GetProperty("id").GetGuid()}/retry", new { });

        Assert.True(retried.StatusCode == HttpStatusCode.OK, await retried.Content.ReadAsStringAsync(Ct));
        Assert.Equal([$"{debit} 12.30", $"{credit} -12.30"], Accounts(await BookedAsync(company, sourceType, made)));
        Assert.Equal([$"{credit} 12.30", $"{debit} -12.30"], Accounts(await BookedAsync(company, $"{sourceType}_reversal", undone)));

        async Task HandleAsync(object message)
        {
            await using var scope = company.Handler.Factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(message, Ct);
        }

        static IEnumerable<string> Accounts(List<string> lines) => lines.Select(line => string.Join(' ', line.Split(' ').Take(2)));
    }

    /// <summary>Posts the one entry the ledger refused, as the accountant does after choosing the account.</summary>
    private static async Task RetriedAsync(RefundCompany company)
    {
        var failure = Assert.Single((await company.ReadAsync("/api/ledger/posting-failures")).EnumerateArray());
        var retried = await company.Sales.PostJsonAsync($"/api/ledger/posting-failures/{failure.GetProperty("id").GetGuid()}/retry", new { });
        Assert.True(retried.StatusCode == HttpStatusCode.OK, await retried.Content.ReadAsStringAsync(Ct));
    }

    private async Task<SalesHarness> AzerbaijaniAsync()
    {
        var company = SalesHarness.OnHost(host.Harness, "move-az", "AZ", "AZN", taxId: "1400057421");
        await company.InitializeAsync();
        return company;
    }

    /// <summary>The lines of what a source posted, the debit first: account, debit less credit, text.</summary>
    private async Task<List<string>> BookedAsync(SalesHarness company, string sourceType, Guid source)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return
        [
            .. await TestDatabase.StringsAsync(
                owner,
                $"""
                 SELECT l.account_code || ' ' || (l.debit - l.credit)::text || ' ' || e.description
                   FROM ledger.journal_lines l JOIN ledger.journal_entries e ON e.id = l.entry_id
                  WHERE e.tenant_id = '{company.Tenant.Value}' AND e.source_type = '{sourceType}' AND e.source_event_id = '{source}'
                  ORDER BY l.debit DESC
                 """,
                Ct),
        ];
    }
}
