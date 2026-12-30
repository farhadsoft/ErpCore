using System.Net;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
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
/// Customer advances in the journal (order plan, PR H3L). What records them is tested in OrderAdvanceTests; here the tests publish the events themselves.
/// The host is shared by the class and every Fact opens its own company, because the balances are company-wide.
/// </summary>
public sealed class AdvancePostingTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private static readonly DateOnly On = new(2026, 11, 28);

    private static readonly DateOnly TakenBackOn = new(2026, 11, 30);

    private static readonly Money Amount = new(50.00m, new Currency("AZN"));

    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "ledger-advance", "AZ", "AZN");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task Every_advance_event_books_its_two_accounts_once_however_often_it_is_delivered()
    {
        var received = Received();
        var refunded = Refunded();
        var applied = Applied();
        var takenBack = TakeBack(applied);
        var undone = Undo(received);
        object[] events = [received, refunded, applied, takenBack, undone];

        foreach (var message in events.Concat(events))
        {
            await HandleAsync(message);
        }

        await AssertBookedAsync("payments.advance", received.AdvanceId, On, ("221", 50m), ("543", -50m));
        await AssertBookedAsync("payments.advance_refund", refunded.RefundId, On, ("543", 50m), ("221", -50m));
        await AssertBookedAsync("payments.advance_application", applied.ApplicationId, On, ("543", 50m), ("211", -50m));
        await AssertBookedAsync("payments.advance_unapply", takenBack.ReversalId, TakenBackOn, ("211", 50m), ("543", -50m));
        await AssertBookedAsync("payments.advance_reversal", undone.ReversalId, TakenBackOn, ("543", 50m), ("221", -50m));
        Assert.Equal(5, await EntryCountAsync());
        Assert.Empty(await FailuresAsync());
    }

    [Theory]
    [InlineData("received")]
    [InlineData("refund")]
    [InlineData("applied")]
    public async Task A_company_that_posted_before_the_account_existed_gets_it_with_its_first_advance(string kind)
    {
        await OldChartAsync();

        Assert.Null((await ReadinessAsync()).Error);
        Assert.Null(await MappedAsync());

        await HandleAsync(EventOf(kind));

        Assert.Empty(await FailuresAsync());
        Assert.Equal("543", await MappedAsync());
        Assert.Equal(
            ("Alınmış qısamüddətli avanslar", "liability"),
            await InCompanyAsync(async db =>
            {
                var added = await db.Accounts.AsNoTracking().SingleAsync(account => account.Code == "543", Ct);
                return (added.Name, added.Type);
            }));
    }

    [Theory]
    [InlineData("received", "payments.advance")]
    [InlineData("refund", "payments.advance_refund")]
    [InlineData("applied", "payments.advance_application")]
    public async Task A_companys_own_543_is_never_taken_and_the_posting_waits_for_a_mapping(string kind, string sourceType)
    {
        await OldChartAsync();
        await CreateAccountAsync("543", "Own account");

        Assert.Equal("ledger.role_unmapped", (await ReadinessAsync()).Error?.Code);
        await HandleAsync(EventOf(kind));

        var failure = Assert.Single(await FailuresAsync());
        Assert.Equal((sourceType, "ledger.role_unmapped"), (failure.SourceType, failure.ErrorCode));
        Assert.Null(await MappedAsync());

        await CreateAccountAsync("545", "Advances");
        await MapAsync("customer_advances", "545");
        Assert.Null((await ReadinessAsync()).Error);
        await AssertSucceededAsync(await RetryAsync(failure));

        Assert.NotNull(Assert.Single(await FailuresAsync()).ResolvedAt);
        var booked = Assert.Single(await EntriesAsync(sourceType, failure.SourceEventId));
        Assert.Equal(kind == "received" ? -50m : 50m, Lines(booked)["545"]);
    }

    [Theory]
    [InlineData("received")]
    [InlineData("refund")]
    public async Task An_undo_before_its_original_waits_and_its_retry_brings_the_accounts_to_zero(string kind)
    {
        var original = EventOf(kind);
        var undo = original is AdvanceReceived received ? Undo(received) : Undo((AdvanceRefunded)original);
        await HandleAsync(undo);

        var failure = Assert.Single(await FailuresAsync());
        Assert.Equal(("payments.advance_reversal", "ledger.original_not_booked"), (failure.SourceType, failure.ErrorCode));

        await HandleAsync(original);
        await AssertSucceededAsync(await RetryAsync(failure));

        Assert.NotNull(Assert.Single(await FailuresAsync()).ResolvedAt);
        Assert.Single(await EntriesAsync("payments.advance_reversal", undo.ReversalId));
        Assert.Equal(2, await EntryCountAsync());
        Assert.All(await BalancesAsync(), balance => Assert.Equal(0m, balance.Value));
    }

    [Fact]
    public async Task A_parked_take_back_is_retried_as_a_take_back_and_books_receivables_against_the_advances()
    {
        var applied = Applied();
        var takenBack = TakeBack(applied);
        await HandleAsync(takenBack);

        var failure = Assert.Single(await FailuresAsync());
        Assert.Equal(("payments.advance_unapply", "ledger.original_not_booked"), (failure.SourceType, failure.ErrorCode));

        await HandleAsync(applied);
        await AssertSucceededAsync(await RetryAsync(failure));

        Assert.NotNull(Assert.Single(await FailuresAsync()).ResolvedAt);
        await AssertBookedAsync("payments.advance_unapply", takenBack.ReversalId, TakenBackOn, ("211", 50m), ("543", -50m));
        Assert.All(await BalancesAsync(), balance => Assert.Equal(0m, balance.Value));
    }

    [Fact]
    public async Task An_undo_and_a_take_back_leave_the_accounts_of_the_original_after_the_role_was_mapped_elsewhere()
    {
        var received = Received();
        var applied = Applied();
        await HandleAsync(received);
        await HandleAsync(applied);
        await CreateAccountAsync("545", "Advances");
        await MapAsync("customer_advances", "545");

        await HandleAsync(Undo(received));
        await HandleAsync(TakeBack(applied));

        var balances = await BalancesAsync();
        Assert.Equal(["211", "221", "543"], balances.Keys.Order());
        Assert.All(balances, balance => Assert.Equal(0m, balance.Value));
    }

    [Fact]
    public async Task An_undo_of_an_unknown_kind_is_a_fault_and_books_nothing()
    {
        var received = Received();
        await HandleAsync(received);

        await Assert.ThrowsAnyAsync<Exception>(() => HandleAsync(Undo(received) with { OriginalKind = "applied" }));

        Assert.Equal(1, await EntryCountAsync());
    }

    [Fact]
    public async Task Readiness_accepts_a_new_company_and_writes_nothing()
    {
        Assert.Null((await ReadinessAsync()).Error);

        Assert.Equal(0, await InCompanyAsync(db => db.Accounts.CountAsync(Ct)));
        Assert.Equal(0, await InCompanyAsync(db => db.AccountRoles.CountAsync(Ct)));
    }

    [Fact]
    public async Task Readiness_refuses_a_new_company_whose_own_account_has_the_code()
    {
        await CreateAccountAsync("543", "Own account");

        Assert.Equal("ledger.role_unmapped", (await ReadinessAsync()).Error?.Code);
    }

    [Fact]
    public async Task Readiness_refuses_an_inactive_account()
    {
        await HandleAsync(Received());
        await OwnerAsync("UPDATE ledger.accounts SET is_active = false WHERE code = '543' AND tenant_id = '{0}'");

        var refused = (await ReadinessAsync()).Error;
        Assert.Equal("ledger.account_unknown", refused?.Code);
        Assert.Equal("543", refused?.Extensions?["account"]);
    }

    [Fact]
    public async Task Readiness_refuses_a_country_whose_chart_has_no_account_for_advances()
    {
        await using var polish = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "ledger-advance-pl");
        await polish.InitializeAsync();

        Assert.Equal("ledger.role_unmapped", (await ReadinessAsync(polish)).Error?.Code);
    }

    [Fact]
    public async Task No_advance_entry_can_be_reversed_by_hand()
    {
        var received = Received();
        var applied = Applied();
        foreach (var message in new object[] { received, Refunded(), applied, TakeBack(applied), Undo(received) })
        {
            await HandleAsync(message);
        }

        var entries = await InCompanyAsync(db => db.JournalEntries.AsNoTracking().Select(entry => entry.Id).ToListAsync(Ct));
        Assert.Equal(5, entries.Count);
        foreach (var entry in entries)
        {
            var answer = await _sales.PostJsonAsync($"/api/ledger/entries/{entry.Value}/reverse", new { date = "2026-11-30" });
            Assert.Equal(HttpStatusCode.Conflict, answer.StatusCode);
            Assert.Equal("ledger.reverse_payment_instead", await SalesHarness.CodeOf(answer));
        }

        Assert.Equal(5, await EntryCountAsync());
    }

    private object EventOf(string kind) => kind switch
    {
        "received" => Received(),
        "refund" => Refunded(),
        _ => Applied(),
    };

    private AdvanceReceived Received() =>
        new(Guid.CreateVersion7(), _sales.Tenant, Guid.CreateVersion7(), On, "cash", Amount, null);

    private AdvanceRefunded Refunded() =>
        new(Guid.CreateVersion7(), _sales.Tenant, Guid.CreateVersion7(), On, "cash", Amount, null);

    private AdvanceApplied Applied() =>
        new(Guid.CreateVersion7(), _sales.Tenant, Guid.CreateVersion7(), Guid.CreateVersion7(), On, Amount, null);

    private static AdvanceApplicationReversed TakeBack(AdvanceApplied applied) =>
        new(Guid.CreateVersion7(), applied.TenantId, applied.ApplicationId, applied.OrderId, applied.InvoiceId, TakenBackOn, applied.Amount, null);

    private static AdvanceReversed Undo(AdvanceReceived received) =>
        new(Guid.CreateVersion7(), received.TenantId, received.AdvanceId, AdvanceKinds.Received, received.OrderId, TakenBackOn, received.Method, received.Amount, null);

    private static AdvanceReversed Undo(AdvanceRefunded refunded) =>
        new(Guid.CreateVersion7(), refunded.TenantId, refunded.RefundId, AdvanceKinds.Refund, refunded.OrderId, TakenBackOn, refunded.Method, refunded.Amount, null);

    /// <summary>A chart as it was imported before the role existed: the company has an entry and neither the role nor the account.</summary>
    private async Task OldChartAsync()
    {
        await HandleAsync(new PaymentRecorded(Guid.CreateVersion7(), _sales.Tenant, Guid.CreateVersion7(), On, "cash", Amount, null));
        await OwnerAsync(
            "DELETE FROM ledger.account_roles WHERE role = 'customer_advances' AND tenant_id = '{0}'; "
            + "DELETE FROM ledger.accounts WHERE code = '543' AND tenant_id = '{0}'");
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

    private Task<Result> ReadinessAsync() => ReadinessAsync(_sales);

    private static async Task<Result> ReadinessAsync(SalesHarness company)
    {
        await using var scope = company.Handler.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = company.Tenant;
        return await scope.ServiceProvider.GetRequiredService<ICustomerAdvanceReadiness>().CheckAsync(Ct);
    }

    private async Task<T> InCompanyAsync<T>(Func<LedgerDbContext, Task<T>> read)
    {
        await using var scope = _sales.Handler.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = _sales.Tenant;
        return await read(scope.ServiceProvider.GetRequiredService<LedgerDbContext>());
    }

    private Task<string?> MappedAsync() =>
        InCompanyAsync(db => db.AccountRoles.AsNoTracking()
            .Where(role => role.Role == "customer_advances")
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
