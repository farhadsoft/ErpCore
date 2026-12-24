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
/// The booking that takes a payment back (<see cref="PaymentReversed"/>). The tests publish the event themselves, which reaches the states the route refuses.
/// Reversals made by hand are written straight into the journal, under the keys the hand action uses: that action will refuse payment
/// entries once a payment can be reversed.
///
/// The host is shared by the class and every Fact opens its own company, because the balances are company-wide.
/// </summary>
public sealed class PaymentReversalPostingTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private static readonly DateOnly PaidOn = new(2026, 11, 28);

    private static readonly DateOnly TakenBackOn = new(2026, 11, 30);

    private static readonly Money Amount = new(50.00m, new Currency("PLN"));

    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "ledger-undo");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task A_reversal_uses_the_accounts_of_the_original_entry_after_the_roles_were_mapped_elsewhere()
    {
        var payment = await BookedPaymentAsync();
        await MapToNewAccountAsync("bank", "998", "asset");
        await MapToNewAccountAsync("receivables", "999", "asset");

        var reversal = Undo(payment);
        await HandleAsync(reversal);

        var booked = Assert.Single(await EntriesAsync(LedgerSourceTypes.PaymentReversal, reversal.ReversalId));
        Assert.Equal(new Dictionary<string, decimal> { ["120"] = -50.00m, ["200"] = 50.00m }, Lines(booked));
        Assert.Equal(TakenBackOn, booked.Date);
        await AssertNetZeroAsync();
    }

    [Fact]
    public async Task A_reversal_before_its_original_is_refused_and_the_retry_books_it_once_the_original_is_there()
    {
        var payment = Payment();
        var reversal = Undo(payment);
        await HandleAsync(reversal);

        var failure = Assert.Single(await FailuresAsync());
        Assert.Equal(LedgerSourceTypes.PaymentReversal, failure.SourceType);
        Assert.Equal("ledger.original_not_booked", failure.ErrorCode);
        Assert.Equal(
            "The original record is not booked yet. Book the original record first, then retry this one.",
            failure.ErrorMessage);
        Assert.Equal(0, await EntryCountAsync());

        var early = await RetryAsync(failure);
        Assert.False(early.IsSuccessStatusCode);
        Assert.Equal("ledger.original_not_booked", await SalesHarness.CodeOf(early));
        Assert.Null(Assert.Single(await FailuresAsync()).ResolvedAt);
        Assert.Equal(0, await EntryCountAsync());

        await HandleAsync(payment);
        await AssertSucceededAsync(await RetryAsync(failure));
        await AssertSucceededAsync(await RetryAsync(failure));

        Assert.Single(await EntriesAsync(LedgerSourceTypes.PaymentReversal, reversal.ReversalId));
        Assert.Equal(2, await EntryCountAsync());
        Assert.NotNull(Assert.Single(await FailuresAsync()).ResolvedAt);
        await AssertNetZeroAsync();
    }

    [Fact]
    public async Task A_refund_reversal_uses_the_accounts_of_the_refunds_entry_after_the_roles_were_mapped_elsewhere()
    {
        var refund = Refund();
        await HandleAsync(refund);
        await MapToNewAccountAsync("bank", "998", "asset");
        await MapToNewAccountAsync("receivables", "999", "asset");

        var reversal = Undo(refund);
        await HandleAsync(reversal);
        await HandleAsync(reversal);

        var booked = Assert.Single(await EntriesAsync(LedgerSourceTypes.RefundReversal, reversal.ReversalId));
        Assert.Equal(new Dictionary<string, decimal> { ["120"] = 50.00m, ["200"] = -50.00m }, Lines(booked));
        Assert.Equal(TakenBackOn, booked.Date);
        Assert.Equal(2, await EntryCountAsync());
        await AssertNetZeroAsync();
    }

    [Fact]
    public async Task A_refund_reversal_before_its_original_is_refused_and_the_retry_books_it_once_the_original_is_there()
    {
        var refund = Refund();
        var reversal = Undo(refund);
        await HandleAsync(reversal);

        var failure = Assert.Single(await FailuresAsync());
        Assert.Equal(LedgerSourceTypes.RefundReversal, failure.SourceType);
        Assert.Equal("ledger.original_not_booked", failure.ErrorCode);
        Assert.Equal(0, await EntryCountAsync());

        await HandleAsync(refund);
        await AssertSucceededAsync(await RetryAsync(failure));

        Assert.Single(await EntriesAsync(LedgerSourceTypes.RefundReversal, reversal.ReversalId));
        Assert.NotNull(Assert.Single(await FailuresAsync()).ResolvedAt);
        await AssertNetZeroAsync();
    }

    [Theory]
    [InlineData(0, 1, true)]
    [InlineData(1, 3, false)]
    [InlineData(2, 3, false)]
    public async Task The_payment_is_taken_back_once_however_often_its_entry_was_reversed_by_hand(
        int reversedByHand,
        int paymentEntries,
        bool linked)
    {
        var payment = await BookedPaymentAsync();
        var original = await StoredAsync(LedgerSourceTypes.Payment, payment.PaymentId);
        await ReverseByHandAsync(original, reversedByHand);

        var reversal = Undo(payment);
        await HandleAsync(reversal);

        // The document view asks for each document's own entries: the payment's whole chain, and the reversal's one entry.
        var chain = await EntriesAsync(LedgerSourceTypes.Payment, payment.PaymentId);
        Assert.Equal(paymentEntries, chain.Count);
        Assert.Equal(
            chain.Take(paymentEntries - 1).Select(entry => (Guid?)entry.Id),
            chain.Skip(1).Select(entry => entry.ReversesEntryId));
        var booked = Assert.Single(await EntriesAsync(LedgerSourceTypes.PaymentReversal, reversal.ReversalId));
        Assert.Equal(new Dictionary<string, decimal> { ["120"] = -50.00m, ["200"] = 50.00m }, Lines(booked));
        Assert.Equal(linked ? original.Id.Value : null, booked.ReversesEntryId);
        Assert.Equal(paymentEntries + 1, await EntryCountAsync());
        Assert.Empty(await FailuresAsync());
        await AssertNetZeroAsync();
    }

    /// <summary>The hand reversal is dated the day after the payment; the payment is taken back before, on and after that day.</summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    public async Task A_hand_reversal_is_never_undone_before_its_own_date(int takenBackAfter, int undoneAfter)
    {
        var payment = await BookedPaymentAsync();
        var hand = await ReverseByHandAsync(await StoredAsync(LedgerSourceTypes.Payment, payment.PaymentId), 1);
        var reversal = Undo(payment) with { ReversalDate = PaidOn.AddDays(takenBackAfter) };

        await HandleAsync(reversal);

        Assert.Equal(PaidOn.AddDays(undoneAfter), (await StoredAsync($"{hand.SourceType}.reversal", hand.Id.Value)).Date);
        Assert.Equal(PaidOn.AddDays(takenBackAfter), (await StoredAsync(LedgerSourceTypes.PaymentReversal, reversal.ReversalId)).Date);

        // The payment counts on the day it was paid, unless it was taken back that same day, and on no day after.
        Assert.Equal(takenBackAfter == 0 ? 0m : 50.00m, await BankOnAsync(PaidOn));
        Assert.Equal(0m, await BankOnAsync(PaidOn.AddDays(1)));
        Assert.Equal(0m, await BankOnAsync(PaidOn.AddDays(2)));
        await AssertNetZeroAsync();
    }

    [Fact]
    public async Task A_chain_longer_than_the_limit_stays_refused_and_books_nothing()
    {
        // The source type column holds 40 characters, which is two hand reversals of a payment, so today no company can have this
        // chain. The bound must still hold if the column ever grows: this class's own database gets a wider one.
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            await TestDatabase.ExecuteAsync(owner, "ALTER TABLE ledger.journal_entries ALTER COLUMN source_type TYPE varchar(200)", Ct);
        }

        var payment = await BookedPaymentAsync();
        await ReverseByHandAsync(await StoredAsync(LedgerSourceTypes.Payment, payment.PaymentId), 8);

        await HandleAsync(Undo(payment));

        var failure = Assert.Single(await FailuresAsync());
        Assert.Equal("ledger.reversal_chain_too_long", failure.ErrorCode);
        var retried = await RetryAsync(failure);
        Assert.False(retried.IsSuccessStatusCode);
        Assert.Equal("ledger.reversal_chain_too_long", await SalesHarness.CodeOf(retried));
        Assert.Null(Assert.Single(await FailuresAsync()).ResolvedAt);
        Assert.Equal(9, await EntryCountAsync());
    }

    [Fact]
    public async Task A_refused_posting_of_an_unknown_source_has_no_retry()
    {
        await InCompanyAsync(async db =>
        {
            db.PostingFailures.Add(PostingFailure.Create(
                _sales.Tenant, "payments.unheard_of", Guid.CreateVersion7(), "{}", "ledger.test", "Test", DateTimeOffset.UtcNow));
            return await db.SaveChangesAsync(Ct);
        });

        var retried = await RetryAsync(Assert.Single(await FailuresAsync()));

        Assert.False(retried.IsSuccessStatusCode);
        Assert.Equal("ledger.source_unknown", await SalesHarness.CodeOf(retried));
    }

    [Fact]
    public async Task A_reversal_delivered_twice_is_booked_once()
    {
        var reversal = Undo(await BookedPaymentAsync());

        await HandleAsync(reversal);
        await HandleAsync(reversal);

        Assert.Equal(2, await EntryCountAsync());
        Assert.Empty(await FailuresAsync());
        await AssertNetZeroAsync();
    }

    [Fact]
    public async Task Two_deliveries_at_once_book_one_reversal_and_neither_fails()
    {
        var payment = await BookedPaymentAsync();
        var original = await StoredAsync(LedgerSourceTypes.Payment, payment.PaymentId);
        var reversal = Undo(payment);

        // The other delivery has written its entry and not committed yet, so this one cannot see it and meets it at the unique index.
        var other = original.Reverse(
            TakenBackOn, DateTimeOffset.UtcNow, "Reversal", LedgerSourceTypes.PaymentReversal, reversal.ReversalId, linked: true);
        await HandleWhileHeldAsync(reversal, original, other);

        Assert.Equal(other.Id, (await StoredAsync(LedgerSourceTypes.PaymentReversal, reversal.ReversalId)).Id);
        Assert.Equal(2, await EntryCountAsync());
        Assert.Empty(await FailuresAsync());
        await AssertNetZeroAsync();
    }

    [Fact]
    public async Task A_hand_reversal_that_wins_the_race_makes_the_booking_fail_whole_and_the_retry_books_it()
    {
        var payment = await BookedPaymentAsync();
        var hand = await ReverseByHandAsync(await StoredAsync(LedgerSourceTypes.Payment, payment.PaymentId), 1);
        var reversal = Undo(payment);

        // The accountant is reversing the hand reversal: the very entry the booking has to make first.
        await HandleWhileHeldAsync(reversal, hand, hand.Reverse(TakenBackOn, DateTimeOffset.UtcNow));

        var failure = Assert.Single(await FailuresAsync());
        Assert.Equal("ledger.reversal_conflict", failure.ErrorCode);
        Assert.Empty(await EntriesAsync(LedgerSourceTypes.PaymentReversal, reversal.ReversalId));
        Assert.Equal(3, await EntryCountAsync());

        await AssertSucceededAsync(await RetryAsync(failure));

        var booked = Assert.Single(await EntriesAsync(LedgerSourceTypes.PaymentReversal, reversal.ReversalId));
        Assert.Null(booked.ReversesEntryId);
        Assert.Equal(4, await EntryCountAsync());
        Assert.NotNull(Assert.Single(await FailuresAsync()).ResolvedAt);
        await AssertNetZeroAsync();
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 4)]
    public async Task Parallel_deliveries_book_once_and_none_fails(int reversedByHand, int entriesEach)
    {
        // The order in which two transactions take the keys is chance, so one round proves nothing.
        for (var round = 1; round <= 20; round++)
        {
            var payment = Payment();
            await HandleAsync(payment);
            await ReverseByHandAsync(await StoredAsync(LedgerSourceTypes.Payment, payment.PaymentId), reversedByHand);
            var reversal = Undo(payment);

            await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => HandleAsync(reversal), Ct)));

            Assert.Equal(round * entriesEach, await EntryCountAsync());
            Assert.Empty(await FailuresAsync());
        }

        await AssertNetZeroAsync();
    }

    [Fact]
    public async Task Parallel_retries_book_once_and_resolve_the_failure()
    {
        for (var round = 1; round <= 10; round++)
        {
            var payment = Payment();
            var reversal = Undo(payment);
            await HandleAsync(reversal);
            var failure = (await FailuresAsync()).Single(row => row.SourceEventId == reversal.ReversalId);
            await HandleAsync(payment);
            await ReverseByHandAsync(await StoredAsync(LedgerSourceTypes.Payment, payment.PaymentId), 1);

            foreach (var answer in await Task.WhenAll(RetryAsync(failure), RetryAsync(failure), RetryAsync(failure)))
            {
                await AssertSucceededAsync(answer);
            }

            Assert.Equal(round * 4, await EntryCountAsync());
            Assert.All(await FailuresAsync(), row => Assert.NotNull(row.ResolvedAt));
        }
    }

    private PaymentRecorded Payment() =>
        new(Guid.CreateVersion7(), _sales.Tenant, Guid.CreateVersion7(), PaidOn, "bank", Amount, null);

    private static PaymentReversed Undo(PaymentRecorded payment) =>
        new(Guid.CreateVersion7(), payment.TenantId, payment.PaymentId, payment.InvoiceId, TakenBackOn, payment.Method, payment.Amount, null);

    private PaymentRefunded Refund() =>
        new(Guid.CreateVersion7(), _sales.Tenant, Guid.CreateVersion7(), PaidOn, "bank", Amount, Guid.CreateVersion7());

    private static RefundReversed Undo(PaymentRefunded refund) =>
        new(Guid.CreateVersion7(), refund.TenantId, refund.RefundId, refund.InvoiceId, TakenBackOn, refund.Method, refund.Amount, null);

    private async Task<PaymentRecorded> BookedPaymentAsync()
    {
        var payment = Payment();
        await HandleAsync(payment);
        Assert.Equal(1, await EntryCountAsync());
        return payment;
    }

    /// <summary>Runs the message's handler inline: an exception that leaves the handler fails the test.</summary>
    private async Task HandleAsync(object message)
    {
        await using var scope = _sales.Handler.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(message, Ct);
    }

    /// <summary>
    /// Handles the message while another transaction has written <paramref name="other"/> and not committed: the handler reads without
    /// seeing it, its insert waits on the same key, and the commit makes that insert fail.
    /// </summary>
    private Task<bool> HandleWhileHeldAsync(PaymentReversed message, JournalEntry reversed, JournalEntry other) =>
        InCompanyAsync(async db =>
        {
            await using var held = await db.Database.BeginTransactionAsync(Ct);
            await AddMirroredAsync(db, reversed, other);
            await db.SaveChangesAsync(Ct);

            var handling = HandleAsync(message);
            await using var watcher = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
            await Eventually.UntilAsync(
                token => TestDatabase.CountAsync(
                    watcher,
                    "SELECT count(*) FROM pg_locks l JOIN pg_stat_activity a ON a.pid = l.pid WHERE NOT l.granted AND a.datname = current_database()",
                    token),
                waiting => waiting > 0,
                "the booking waiting on the key the other transaction holds",
                Ct);

            await held.CommitAsync(Ct);
            await handling;
            return true;
        });

    /// <summary>Reverses the entry, then the reversal, and so on; returns the last one.</summary>
    private Task<JournalEntry> ReverseByHandAsync(JournalEntry entry, int times) =>
        InCompanyAsync(async db =>
        {
            var last = entry;
            for (var link = 0; link < times; link++)
            {
                var reversal = last.Reverse(PaidOn.AddDays(1), DateTimeOffset.UtcNow);
                await AddMirroredAsync(db, last, reversal);
                await db.SaveChangesAsync(Ct);
                last = reversal;
            }

            return last;
        });

    private static async Task AddMirroredAsync(LedgerDbContext db, JournalEntry reversed, JournalEntry reversal)
    {
        var lines = await db.JournalLines.AsNoTracking().Where(line => line.EntryId == reversed.Id).OrderBy(line => line.LineNo).ToListAsync(Ct);
        Assert.Equal(2, lines.Count);
        db.JournalEntries.Add(reversal);
        db.JournalLines.AddRange(lines.Select(line => JournalLineRow.From(
            reversal.TenantId,
            reversal.Id,
            line.LineNo,
            new JournalLine(new AccountCode(line.AccountCode), line.Debit, line.Credit, new Currency(line.Currency)).Mirror())));
    }

    private Task<JournalEntry> StoredAsync(string sourceType, Guid sourceId) =>
        InCompanyAsync(db => db.JournalEntries.AsNoTracking().SingleAsync(
            entry => entry.SourceType == sourceType && entry.SourceEventId == sourceId, Ct));

    private Task<int> EntryCountAsync() => InCompanyAsync(db => db.JournalEntries.CountAsync(Ct));

    private Task<List<PostingFailure>> FailuresAsync() => InCompanyAsync(db => db.PostingFailures.AsNoTracking().ToListAsync(Ct));

    /// <summary>The balance of the bank account with the entries dated up to and including <paramref name="date"/>.</summary>
    private Task<decimal> BankOnAsync(DateOnly date) =>
        InCompanyAsync(db => db.JournalLines
            .Where(line => line.AccountCode == "120" && db.JournalEntries.Any(entry => entry.Id == line.EntryId && entry.Date <= date))
            .SumAsync(line => line.Debit - line.Credit, Ct));

    private async Task AssertNetZeroAsync()
    {
        var perAccount = await InCompanyAsync(db => db.JournalLines
            .GroupBy(line => line.AccountCode)
            .Select(group => new { Account = group.Key, Net = group.Sum(line => line.Debit - line.Credit) })
            .ToListAsync(Ct));
        Assert.Equal(["120", "200"], perAccount.Select(row => row.Account).Order());
        Assert.All(perAccount, row => Assert.Equal(0m, row.Net));
    }

    private async Task<T> InCompanyAsync<T>(Func<LedgerDbContext, Task<T>> read)
    {
        await using var scope = _sales.Handler.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = _sales.Tenant;
        return await read(scope.ServiceProvider.GetRequiredService<LedgerDbContext>());
    }

    private async Task MapToNewAccountAsync(string role, string code, string type)
    {
        await AssertSucceededAsync(await _sales.PostJsonAsync("/api/ledger/accounts", new { code, name = $"New {role}", type }));
        await AssertSucceededAsync(await _sales.PutJsonAsync($"/api/ledger/roles/{role}", new { accountCode = code }));
    }

    private Task<HttpResponseMessage> RetryAsync(PostingFailure failure) =>
        _sales.PostJsonAsync($"/api/ledger/posting-failures/{failure.Id.Value}/retry", new { });

    private static async Task AssertSucceededAsync(HttpResponseMessage response) =>
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));

    /// <summary>
    /// The entries of one document as the ledger lists them. The endpoint over this answers for sales documents only, so a payment's
    /// entries are asked for here.
    /// </summary>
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
