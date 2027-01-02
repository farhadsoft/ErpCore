using System.Net;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Ledger.Application;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Ledger.Domain;
using ErpCore.Modules.Ledger.Infrastructure;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;

namespace ErpCore.IntegrationTests.Ledger;

/// <summary>
/// Customers' old advances in the journal (ERPCO-1076). The tests publish the events themselves, to deliver them twice and out of
/// order. The host is shared by the class and every Fact opens its own company, because the balances are company-wide.
/// </summary>
public sealed class OpeningAdvancePostingTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Start = new(2026, 11, 1);

    private static readonly Money Amount = new(50.00m, new Currency("AZN"));

    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "ledger-old-advance", "AZ", "AZN");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task An_advance_and_its_reversal_are_booked_once_however_often_they_are_delivered()
    {
        var recorded = Recorded();
        var reversed = TakeBack(recorded);
        object[] events = [recorded, reversed];

        foreach (var message in events.Concat(events))
        {
            await HandleAsync(message);
        }

        await AssertBookedAsync("payments.opening_advance", recorded.AdvanceId, Start, ("000", 50m), ("543", -50m));
        await AssertBookedAsync("payments.opening_advance_reversal", reversed.ReversalId, Start, ("543", 50m), ("000", -50m));
        Assert.Equal(2, await EntryCountAsync());
        Assert.Empty(await FailuresAsync());
    }

    [Fact]
    public async Task A_company_that_posted_without_the_opening_balances_account_gets_it_with_its_first_advance()
    {
        await OldChartAsync();
        Assert.Null((await ReadinessAsync()).Error);
        Assert.Null(await MappedAsync());

        await HandleAsync(Recorded());
        await HandleAsync(Recorded());

        Assert.Empty(await FailuresAsync());
        Assert.Equal("000", await MappedAsync());
        Assert.Equal(1, await InCompanyAsync(db => db.Accounts.CountAsync(account => account.Code == "000", Ct)));
    }

    [Fact]
    public async Task A_companys_own_000_is_never_taken_and_the_advance_waits_for_a_mapping()
    {
        await OldChartAsync();
        await CreateAccountAsync("000", "Own account");
        var recorded = Recorded();

        Assert.Equal("ledger.role_unmapped", (await ReadinessAsync()).Error?.Code);
        await HandleAsync(recorded);

        var failure = Assert.Single(await FailuresAsync());
        Assert.Equal(("payments.opening_advance", "ledger.role_unmapped"), (failure.SourceType, failure.ErrorCode));
        Assert.Null(await MappedAsync());

        await CreateAccountAsync("001", "Opening balances");
        await MapAsync("opening_balance", "001");
        Assert.Null((await ReadinessAsync()).Error);
        await AssertSucceededAsync(await RetryAsync(failure));

        Assert.NotNull(Assert.Single(await FailuresAsync()).ResolvedAt);
        await AssertBookedAsync("payments.opening_advance", recorded.AdvanceId, Start, ("001", 50m), ("543", -50m));
    }

    [Fact]
    public async Task A_reversal_before_its_advance_waits_and_its_retry_brings_the_accounts_to_zero()
    {
        var recorded = Recorded();
        var reversed = TakeBack(recorded);
        await HandleAsync(reversed);

        var failure = Assert.Single(await FailuresAsync());
        Assert.Equal(("payments.opening_advance_reversal", "ledger.original_not_booked"), (failure.SourceType, failure.ErrorCode));

        await HandleAsync(recorded);
        await AssertSucceededAsync(await RetryAsync(failure));

        Assert.NotNull(Assert.Single(await FailuresAsync()).ResolvedAt);
        Assert.Single(await EntriesAsync("payments.opening_advance_reversal", reversed.ReversalId));
        Assert.Equal(2, await EntryCountAsync());
        Assert.All(await BalancesAsync(), balance => Assert.Equal(0m, balance.Value));
    }

    [Fact]
    public async Task A_reversal_leaves_the_accounts_of_the_advance_after_the_role_was_mapped_elsewhere_and_no_hand_does_it()
    {
        var recorded = Recorded();
        await HandleAsync(recorded);
        await CreateAccountAsync("001", "Opening balances");
        await MapAsync("opening_balance", "001");

        await HandleAsync(TakeBack(recorded));

        var balances = await BalancesAsync();
        Assert.Equal(["000", "543"], balances.Keys.Order());
        Assert.All(balances, balance => Assert.Equal(0m, balance.Value));

        var entries = await InCompanyAsync(db => db.JournalEntries.AsNoTracking().Select(entry => entry.Id).ToListAsync(Ct));
        foreach (var entry in entries)
        {
            var answer = await _sales.PostJsonAsync($"/api/ledger/entries/{entry.Value}/reverse", new { date = "2026-11-30" });
            Assert.Equal(HttpStatusCode.Conflict, answer.StatusCode);
            Assert.Equal("ledger.reverse_payment_instead", await SalesHarness.CodeOf(answer));
        }

        Assert.Equal(2, await EntryCountAsync());
    }

    [Fact]
    public async Task A_give_back_and_its_undo_are_booked_once_and_an_undo_that_comes_first_waits()
    {
        var advance = Recorded();
        await HandleAsync(advance);
        var givenBack = new AdvanceRefunded(
            Guid.CreateVersion7(), _sales.Tenant, null, Start.AddDays(3), "bank", new Money(20.00m, new Currency("AZN")), null, advance.AdvanceId);
        var undone = new AdvanceReversed(
            Guid.CreateVersion7(), _sales.Tenant, givenBack.RefundId, AdvanceKinds.Refund, null, Start.AddDays(4), "bank", givenBack.Amount, null, advance.AdvanceId);

        await HandleAsync(undone);
        var failure = Assert.Single(await FailuresAsync());
        Assert.Equal(("payments.advance_reversal", "ledger.original_not_booked"), (failure.SourceType, failure.ErrorCode));

        await HandleAsync(givenBack);
        await HandleAsync(givenBack);
        await AssertBookedAsync("payments.advance_refund", givenBack.RefundId, Start.AddDays(3), ("543", 20m), ("223", -20m));
        await AssertSucceededAsync(await RetryAsync(failure));
        await HandleAsync(undone);

        await AssertBookedAsync("payments.advance_reversal", undone.ReversalId, Start.AddDays(4), ("223", 20m), ("543", -20m));
        Assert.Equal(3, await EntryCountAsync());
        Assert.Equal((-50m, 0m), ((await BalancesAsync())["543"], (await BalancesAsync())["223"]));
    }

    private CustomerOpeningAdvanceRecorded Recorded() =>
        new(Guid.CreateVersion7(), _sales.Tenant, Guid.CreateVersion7(), "AV-17", Start, Amount, null);

    private static CustomerOpeningAdvanceReversed TakeBack(CustomerOpeningAdvanceRecorded recorded) =>
        new(Guid.CreateVersion7(), recorded.TenantId, recorded.AdvanceId, recorded.EntryDate, recorded.Amount, null);

    /// <summary>A chart without the opening balances account: the company has an entry and neither the role nor the account.</summary>
    private async Task OldChartAsync()
    {
        await HandleAsync(new PaymentRecorded(Guid.CreateVersion7(), _sales.Tenant, Guid.CreateVersion7(), Start, "cash", Amount, null));
        await OwnerAsync(
            "DELETE FROM ledger.account_roles WHERE role = 'opening_balance' AND tenant_id = '{0}'; "
            + "DELETE FROM ledger.accounts WHERE code = '000' AND tenant_id = '{0}'");
        Assert.Null(await MappedAsync());
    }

    private async Task OwnerAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var changed = await TestDatabase.ExecuteAsync(owner, sql.Replace("{0}", _sales.Tenant.Value.ToString(), StringComparison.Ordinal), Ct);
        Assert.True(changed > 0, "The statement changed no row.");
    }

    /// <summary>Runs the message's handler inline: an exception that leaves the handler fails the test.</summary>
    private async Task HandleAsync(object message)
    {
        await using var scope = _sales.Handler.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(message, Ct);
    }

    private async Task<Result> ReadinessAsync()
    {
        await using var scope = _sales.Handler.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = _sales.Tenant;
        return await scope.ServiceProvider.GetRequiredService<IOpeningDebtReadiness>().CheckAsync(Ct);
    }

    private async Task<T> InCompanyAsync<T>(Func<LedgerDbContext, Task<T>> read)
    {
        await using var scope = _sales.Handler.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = _sales.Tenant;
        return await read(scope.ServiceProvider.GetRequiredService<LedgerDbContext>());
    }

    private Task<string?> MappedAsync() =>
        InCompanyAsync(db => db.AccountRoles.AsNoTracking()
            .Where(role => role.Role == "opening_balance")
            .Select(role => (string?)role.AccountCode)
            .SingleOrDefaultAsync(Ct));

    private Task<int> EntryCountAsync() => InCompanyAsync(db => db.JournalEntries.CountAsync(Ct));

    private Task<List<PostingFailure>> FailuresAsync() => InCompanyAsync(db => db.PostingFailures.AsNoTracking().ToListAsync(Ct));

    private Task<Dictionary<string, decimal>> BalancesAsync() =>
        InCompanyAsync(db => db.JournalLines
            .GroupBy(line => line.AccountCode)
            .Select(group => new { Account = group.Key, Net = group.Sum(line => line.Debit - line.Credit) })
            .ToDictionaryAsync(row => row.Account, row => row.Net, Ct));

    private async Task CreateAccountAsync(string code, string name) =>
        await AssertSucceededAsync(await _sales.PostJsonAsync("/api/ledger/accounts", new { code, name, type = "liability" }));

    private async Task MapAsync(string role, string code) =>
        await AssertSucceededAsync(await _sales.PutJsonAsync($"/api/ledger/roles/{role}", new { accountCode = code }));

    private Task<HttpResponseMessage> RetryAsync(PostingFailure failure) =>
        _sales.PostJsonAsync($"/api/ledger/posting-failures/{failure.Id.Value}/retry", new { });

    private static async Task AssertSucceededAsync(HttpResponseMessage response) =>
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));

    private async Task AssertBookedAsync(string sourceType, Guid sourceId, DateOnly date, params (string Account, decimal Net)[] lines)
    {
        var booked = Assert.Single(await EntriesAsync(sourceType, sourceId));
        Assert.Equal(date, booked.Date);
        Assert.Equal(lines.ToDictionary(line => line.Account, line => line.Net), Lines(booked));
    }

    private async Task<IReadOnlyList<EntryView>> EntriesAsync(string sourceType, Guid sourceId)
    {
        await using var scope = _sales.Handler.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = _sales.Tenant;
        var entries = await scope.ServiceProvider.GetRequiredService<ILedgerService>().EntriesForSourceAsync(sourceType, sourceId, Ct);
        return entries.Value;
    }

    private static Dictionary<string, decimal> Lines(EntryView entry) =>
        entry.Lines.ToDictionary(line => line.AccountCode, line => line.Debit - line.Credit);
}
