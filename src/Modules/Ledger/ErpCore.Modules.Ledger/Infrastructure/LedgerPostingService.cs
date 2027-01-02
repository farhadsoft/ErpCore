using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Ledger.Application;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Ledger.Domain;
using ErpCore.Modules.Ledger.Handlers;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Ledger.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using Wolverine.EntityFrameworkCore;

namespace ErpCore.Modules.Ledger.Infrastructure;

/// <summary>
/// Posts one document to the journal, in one transaction: the chart is ensured, the rules build the lines, the entry and its rows are
/// written with their day totals, <see cref="JournalEntryPosted"/> goes through the outbox and the flush commits it all. The (source type, source event id)
/// index makes a redelivered event idempotent. A business refusal (an unmapped role, an unknown account) rolls back and is recorded in
/// <c>posting_failures</c> for the accountant to fix and retry; an infrastructure fault is left to Wolverine.
/// </summary>
internal sealed partial class LedgerPostingService(
    LedgerDbContext db,
    ITenantContext tenant,
    IClock clock,
    ITenantProfileQuery profiles,
    ISalesInvoiceQuery invoices,
    ChartProvisioner charts,
    JournalWriter journal,
    IDbContextOutbox<LedgerDbContext> outbox,
    ILogger<LedgerPostingService> logger) : ILedgerPosting
{
    Task<Result> ILedgerPosting.PostAsync(SalesInvoicePosted message, CancellationToken cancellationToken) =>
        PostAsync(message, PostingRules.SalesInvoice, message.InvoiceId, PostingRules.For, cancellationToken);

    Task<Result> ILedgerPosting.PostAsync(SalesCreditNotePosted message, CancellationToken cancellationToken) =>
        PostAsync(message, PostingRules.SalesCreditNote, message.CreditNoteId, PostingRules.For, cancellationToken);

    Task<Result> ILedgerPosting.PostAsync(StockMoved message, CancellationToken cancellationToken) =>
        PostAsync(message, PostingRules.SourceTypeOf(message.Kind), message.MovementId, PostingRules.For, cancellationToken);

    Task<Result> ILedgerPosting.PostAsync(PaymentRecorded message, CancellationToken cancellationToken) =>
        PostPaymentAsync(message, cancellationToken);

    /// <summary>
    /// A payment's text names its invoice, which only the sales module knows: it is read first, on its own connection, and a number
    /// that cannot be found (another company's id, a draft) leaves the text without one. A payment of an old debt names no invoice.
    /// A retry of a failed payment posts the same way.
    /// </summary>
    public async Task<Result> PostPaymentAsync(PaymentRecorded message, CancellationToken cancellationToken)
    {
        var invoice = message.InvoiceId is { } invoiceId ? await invoices.GetAsync(invoiceId, cancellationToken) : null;
        return await PostAsync(
            message,
            PostingRules.Payment,
            message.PaymentId,
            (posted, chart, currency) => PostingRules.For(posted, chart, currency, invoice?.Number),
            cancellationToken);
    }

    Task<Result> ILedgerPosting.PostAsync(PaymentRefunded message, CancellationToken cancellationToken) =>
        PostRefundAsync(message, cancellationToken);

    Task<Result> ILedgerPosting.PostAsync(PaymentReversed message, CancellationToken cancellationToken) =>
        PostPaymentReversalAsync(message, cancellationToken);

    Task<Result> ILedgerPosting.PostAsync(RefundReversed message, CancellationToken cancellationToken) =>
        PostRefundReversalAsync(message, cancellationToken);

    Task<Result> ILedgerPosting.PostAsync(ExpenseRecorded message, CancellationToken cancellationToken) =>
        PostAsync(message, PostingRules.Expense, message.ExpenseId, PostingRules.For, cancellationToken);

    Task<Result> ILedgerPosting.PostAsync(ExpenseReversed message, CancellationToken cancellationToken) =>
        PostExpenseReversalAsync(message, cancellationToken);

    /// <summary>Money given back names its invoice as a payment does, and a retry posts the same way.</summary>
    public async Task<Result> PostRefundAsync(PaymentRefunded message, CancellationToken cancellationToken)
    {
        var invoice = await invoices.GetAsync(message.InvoiceId, cancellationToken);
        return await PostAsync(
            message,
            PostingRules.Refund,
            message.RefundId,
            (posted, chart, currency) => PostingRules.For(posted, chart, currency, invoice?.Number),
            cancellationToken);
    }

    public Task<Result> PostPaymentReversalAsync(PaymentReversed message, CancellationToken cancellationToken) =>
        PostReversalAsync(
            message,
            PostingRules.Payment,
            message.OriginalPaymentId,
            PostingRules.PaymentReversal,
            message.ReversalId,
            message.ReversalDate,
            cancellationToken);

    public Task<Result> PostRefundReversalAsync(RefundReversed message, CancellationToken cancellationToken) =>
        PostReversalAsync(
            message,
            PostingRules.Refund,
            message.OriginalRefundId,
            PostingRules.RefundReversal,
            message.ReversalId,
            message.ReversalDate,
            cancellationToken);

    public Task<Result> PostExpenseReversalAsync(ExpenseReversed message, CancellationToken cancellationToken) =>
        PostReversalAsync(
            message,
            PostingRules.Expense,
            message.OriginalExpenseId,
            PostingRules.ExpenseReversal,
            message.ReversalId,
            message.ReversalDate,
            cancellationToken);

    Task<Result> ILedgerPosting.PostAsync(OpeningMoneyRecorded message, CancellationToken cancellationToken) =>
        PostAsync(message, PostingRules.Opening, message.OpeningId, PostingRules.For, cancellationToken);

    Task<Result> ILedgerPosting.PostAsync(OpeningMoneyReversed message, CancellationToken cancellationToken) =>
        PostOpeningReversalAsync(message, cancellationToken);

    public Task<Result> PostOpeningReversalAsync(OpeningMoneyReversed message, CancellationToken cancellationToken) =>
        PostReversalAsync(
            message,
            PostingRules.Opening,
            message.OriginalOpeningId,
            PostingRules.OpeningReversal,
            message.ReversalId,
            message.ReversalDate,
            cancellationToken);

    Task<Result> ILedgerPosting.PostAsync(MoneyTransferred message, CancellationToken cancellationToken) =>
        PostAsync(message, PostingRules.Transfer, message.TransferId, PostingRules.For, cancellationToken);

    Task<Result> ILedgerPosting.PostAsync(MoneyTransferReversed message, CancellationToken cancellationToken) =>
        PostTransferReversalAsync(message, cancellationToken);

    public Task<Result> PostTransferReversalAsync(MoneyTransferReversed message, CancellationToken cancellationToken) =>
        PostReversalAsync(
            message,
            PostingRules.Transfer,
            message.OriginalTransferId,
            PostingRules.TransferReversal,
            message.ReversalId,
            message.ReversalDate,
            cancellationToken);

    Task<Result> ILedgerPosting.PostAsync(OwnerMoneyRecorded message, CancellationToken cancellationToken) =>
        PostAsync(message, PostingRules.OwnerMoney, message.OwnerMoneyId, PostingRules.For, cancellationToken);

    Task<Result> ILedgerPosting.PostAsync(OwnerMoneyReversed message, CancellationToken cancellationToken) =>
        PostOwnerMoneyReversalAsync(message, cancellationToken);

    public Task<Result> PostOwnerMoneyReversalAsync(OwnerMoneyReversed message, CancellationToken cancellationToken) =>
        PostReversalAsync(
            message,
            PostingRules.OwnerMoney,
            message.OriginalOwnerMoneyId,
            PostingRules.OwnerMoneyReversal,
            message.ReversalId,
            message.ReversalDate,
            cancellationToken);

    Task<Result> ILedgerPosting.PostAsync(AdvanceReceived message, CancellationToken cancellationToken) =>
        PostAsync(message, PostingRules.Advance, message.AdvanceId, PostingRules.For, cancellationToken);

    Task<Result> ILedgerPosting.PostAsync(AdvanceRefunded message, CancellationToken cancellationToken) =>
        PostAsync(message, PostingRules.AdvanceRefund, message.RefundId, PostingRules.For, cancellationToken);

    Task<Result> ILedgerPosting.PostAsync(AdvanceReversed message, CancellationToken cancellationToken) =>
        PostAdvanceReversalAsync(message, cancellationToken);

    Task<Result> ILedgerPosting.PostAsync(AdvanceApplied message, CancellationToken cancellationToken) =>
        PostAdvanceApplicationAsync(message, cancellationToken);

    Task<Result> ILedgerPosting.PostAsync(AdvanceApplicationReversed message, CancellationToken cancellationToken) =>
        PostAdvanceUnapplyAsync(message, cancellationToken);

    /// <summary>An application names its invoice as a payment does, and a retry posts the same way.</summary>
    public async Task<Result> PostAdvanceApplicationAsync(AdvanceApplied message, CancellationToken cancellationToken)
    {
        var invoice = await invoices.GetAsync(message.InvoiceId, cancellationToken);
        return await PostAsync(
            message,
            PostingRules.AdvanceApplication,
            message.ApplicationId,
            (posted, chart, currency) => PostingRules.For(posted, chart, currency, invoice?.Number),
            cancellationToken);
    }

    /// <summary>The undo of an advance or of one given back. A kind nobody publishes is a fault in the code, never guessed at.</summary>
    public Task<Result> PostAdvanceReversalAsync(AdvanceReversed message, CancellationToken cancellationToken) =>
        PostReversalAsync(
            message,
            message.OriginalKind switch
            {
                AdvanceKinds.Received => PostingRules.Advance,
                AdvanceKinds.Refund => PostingRules.AdvanceRefund,
                _ => throw new InvalidOperationException($"An advance reversal names the unknown kind '{message.OriginalKind}'."),
            },
            message.OriginalAdvanceId,
            PostingRules.AdvanceReversal,
            message.ReversalId,
            message.ReversalDate,
            cancellationToken);

    /// <summary>Advance money taken back from an invoice: the application's own entry, mirrored.</summary>
    public Task<Result> PostAdvanceUnapplyAsync(AdvanceApplicationReversed message, CancellationToken cancellationToken) =>
        PostReversalAsync(
            message,
            PostingRules.AdvanceApplication,
            message.OriginalApplicationId,
            PostingRules.AdvanceUnapply,
            message.ReversalId,
            message.ReversalDate,
            cancellationToken);

    Task<Result> ILedgerPosting.PostAsync(CustomerOpeningDebtRecorded message, CancellationToken cancellationToken) =>
        PostAsync(message, PostingRules.OpeningReceivable, message.DebtId, PostingRules.For, cancellationToken);

    Task<Result> ILedgerPosting.PostAsync(CustomerOpeningDebtReversed message, CancellationToken cancellationToken) =>
        PostOpeningDebtReversalAsync(message, cancellationToken);

    /// <summary>A debt taken back: its own entry, mirrored.</summary>
    public Task<Result> PostOpeningDebtReversalAsync(CustomerOpeningDebtReversed message, CancellationToken cancellationToken) =>
        PostReversalAsync(
            message,
            PostingRules.OpeningReceivable,
            message.OriginalDebtId,
            PostingRules.OpeningReceivableReversal,
            message.ReversalId,
            message.ReversalDate,
            cancellationToken);

    Task<Result> ILedgerPosting.PostAsync(CustomerOpeningAdvanceRecorded message, CancellationToken cancellationToken) =>
        PostAsync(message, PostingRules.OpeningAdvance, message.AdvanceId, PostingRules.For, cancellationToken);

    Task<Result> ILedgerPosting.PostAsync(CustomerOpeningAdvanceReversed message, CancellationToken cancellationToken) =>
        PostOpeningAdvanceReversalAsync(message, cancellationToken);

    /// <summary>An old advance taken back: its own entry, mirrored.</summary>
    public Task<Result> PostOpeningAdvanceReversalAsync(CustomerOpeningAdvanceReversed message, CancellationToken cancellationToken) =>
        PostReversalAsync(
            message,
            PostingRules.OpeningAdvance,
            message.OriginalAdvanceId,
            PostingRules.OpeningAdvanceReversal,
            message.ReversalId,
            message.ReversalDate,
            cancellationToken);

    Task<Result> ILedgerPosting.PostAsync(SupplierPaid message, CancellationToken cancellationToken) =>
        PostAsync(message, PostingRules.SupplierPayment, message.PaymentId, PostingRules.For, cancellationToken);

    Task<Result> ILedgerPosting.PostAsync(SupplierPaymentReversed message, CancellationToken cancellationToken) =>
        PostSupplierPaymentReversalAsync(message, cancellationToken);

    public Task<Result> PostSupplierPaymentReversalAsync(SupplierPaymentReversed message, CancellationToken cancellationToken) =>
        PostReversalAsync(
            message,
            PostingRules.SupplierPayment,
            message.OriginalPaymentId,
            PostingRules.SupplierPaymentReversal,
            message.ReversalId,
            message.ReversalDate,
            cancellationToken);

    Task<Result> ILedgerPosting.PostAsync(SupplierOpeningDebtRecorded message, CancellationToken cancellationToken) =>
        PostAsync(message, PostingRules.OpeningPayable, message.DebtId, PostingRules.For, cancellationToken);

    Task<Result> ILedgerPosting.PostAsync(SupplierOpeningDebtReversed message, CancellationToken cancellationToken) =>
        PostSupplierOpeningDebtReversalAsync(message, cancellationToken);

    public Task<Result> PostSupplierOpeningDebtReversalAsync(SupplierOpeningDebtReversed message, CancellationToken cancellationToken) =>
        PostReversalAsync(
            message,
            PostingRules.OpeningPayable,
            message.OriginalDebtId,
            PostingRules.OpeningPayableReversal,
            message.ReversalId,
            message.ReversalDate,
            cancellationToken);

    /// <summary>The roles a chart imported before they existed is given, inside the transaction of the entry that needs them.</summary>
    private static IReadOnlyList<string> RequiredRoles(object? message) => message switch
    {
        StockMoved moved when PostingRules.IsOpening(moved.Kind) => [ChartProvisioner.OpeningBalanceRole],
        OpeningMoneyRecorded or CustomerOpeningDebtRecorded or SupplierOpeningDebtRecorded => [ChartProvisioner.OpeningBalanceRole],
        CustomerOpeningAdvanceRecorded => [ChartProvisioner.OpeningBalanceRole, PostingRules.CustomerAdvances],
        ExpenseRecorded expense => [PostingRules.ExpenseRole(expense.Category)],
        OwnerMoneyRecorded => [PostingRules.OwnerMoneyRole],
        AdvanceReceived or AdvanceRefunded or AdvanceApplied => [PostingRules.CustomerAdvances],
        _ => [],
    };

    public async Task<Result> PostAsync<TEvent>(
        TEvent message,
        string sourceType,
        Guid sourceEventId,
        Func<TEvent, Chart, Currency, Result<JournalPosting>> build,
        CancellationToken cancellationToken)
    {
        try
        {
            return await PostOnceAsync(message, sourceType, sourceEventId, build, cancellationToken);
        }
        catch (DbUpdateException exception) when (ChartRowTaken(exception))
        {
            // A writer that does not take the company lock added an account or a role while the chart was being merged. The
            // transaction is rolled back, so the whole posting is done once more and reads what that writer left. Only the rows the
            // merge added are forgotten: a retry by hand is tracking its posting failure in this same context.
            foreach (var row in db.ChangeTracker.Entries()
                .Where(row => row.State == EntityState.Added && row.Entity is Account or AccountRole)
                .ToList())
            {
                row.State = EntityState.Detached;
            }

            return await PostOnceAsync(message, sourceType, sourceEventId, build, cancellationToken);
        }
    }

    private async Task<Result> PostOnceAsync<TEvent>(
        TEvent message,
        string sourceType,
        Guid sourceEventId,
        Func<TEvent, Chart, Currency, Result<JournalPosting>> build,
        CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure(new Error("ledger.tenant_required", "The ledger posts inside a company."));
        }

        var profile = await profiles.GetCurrentAsync(cancellationToken);
        if (profile is null)
        {
            return Result.Failure(new Error("ledger.tenant_required", "The ledger posts inside a company."));
        }

        // The cheap idempotency check; the unique index below is the one that actually holds under a concurrent delivery.
        if (await db.JournalEntries.AnyAsync(
                entry => entry.SourceType == sourceType && entry.SourceEventId == sourceEventId,
                cancellationToken))
        {
            return Result.Success();
        }

        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            var chart = await charts.LoadAsync(profile.CountryCode, RequiredRoles(message), cancellationToken);
            if (chart.IsFailure)
            {
                // The refusal is recorded in a transaction of its own, so this one has to be closed first.
                await transaction.RollbackAsync(cancellationToken);
                return await RefuseAsync(message, tenantId, sourceType, sourceEventId, chart.Error!, cancellationToken);
            }

            // A cancelled opening leaves the accounts it was booked to, so its lines come from the stored entry and not from the roles.
            var posting = message is StockMoved { Kind: StockMovementKinds.OpeningCancel } cancelled
                ? PostingRules.ForOpeningCancel(
                    cancelled,
                    await OpeningLinesAsync(cancelled.ReversesMovementId, cancellationToken),
                    profile.BaseCurrency,
                    chart.Value.Language)
                : build(message, chart.Value, profile.BaseCurrency);
            if (posting.IsFailure)
            {
                // The refusal is recorded in a transaction of its own, so this one has to be closed first.
                await transaction.RollbackAsync(cancellationToken);
                return await RefuseAsync(message, tenantId, sourceType, sourceEventId, posting.Error!, cancellationToken);
            }

            if (posting.Value.IsEmpty)
            {
                // Nothing to post (a zero invoice, a transfer, a count line that cost nothing): no entry, and nothing to record either.
                await transaction.CommitAsync(cancellationToken);
                return Result.Success();
            }

            var entry = JournalEntry.Create(
                tenantId,
                posting.Value.Date,
                posting.Value.Lines,
                posting.Value.Description,
                sourceType,
                sourceEventId,
                clock.UtcNow);
            if (entry.IsFailure)
            {
                // The refusal is recorded in a transaction of its own, so this one has to be closed first.
                await transaction.RollbackAsync(cancellationToken);
                return await RefuseAsync(message, tenantId, sourceType, sourceEventId, entry.Error!, cancellationToken);
            }

            try
            {
                // Published first, so that the envelope goes to the database in one trip with the entry and its lines.
                await outbox.PublishAsync(new JournalEntryPosted(entry.Value.Id.Value, tenantId, tenant.UserId));
                await journal.WriteAsync([new JournalPart(entry.Value, posting.Value.Lines)], cancellationToken);

                // The flush commits this transaction.
                await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
                return Result.Success();
            }
            catch (DbUpdateException exception) when (SourceTaken(exception))
            {
                // A concurrent delivery of the same event won: one entry, and both deliveries succeed.
                db.ChangeTracker.Clear();
                return Result.Success();
            }
        }
    }

    /// <summary>
    /// Books the document that takes another one back: the opposite of the lines stored for the original, so a role mapped to another
    /// account since then changes nothing. The accountant may already have reversed the original's entry by hand, and may have reversed
    /// that reversal; the chain says whether the original still counts. When it does not, the last hand reversal is reversed first, so
    /// the original is taken back exactly once whatever the chain was.
    /// </summary>
    private async Task<Result> PostReversalAsync<TEvent>(
        TEvent message,
        string originalType,
        Guid originalId,
        string reversalType,
        Guid reversalId,
        DateOnly date,
        CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure(new Error("ledger.tenant_required", "The ledger posts inside a company."));
        }

        if (await FindAsync(reversalType, reversalId, cancellationToken) is not null)
        {
            return Result.Success();
        }

        var profile = await profiles.GetCurrentAsync(cancellationToken);
        var language = ChartProvisioner.Language(profile?.CountryCode ?? string.Empty);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // As every posting does first: the day totals are shared rows, and two undos could otherwise wait for each other's.
        await db.LockChartAsync(tenantId, cancellationToken);
        var original = await FindAsync(originalType, originalId, cancellationToken);
        if (original is null)
        {
            // The refusal is recorded in a transaction of its own, so this one has to be closed first.
            await transaction.RollbackAsync(cancellationToken);
            return await RefuseAsync(message, tenantId, reversalType, reversalId, OriginalNotBooked, cancellationToken);
        }

        // The original's entry, the entry that reverses it, the entry that reverses that one: the links EntriesForSourceAsync shows.
        var chain = new List<JournalEntry> { original };
        while (await FindAsync($"{chain[^1].SourceType}.reversal", chain[^1].Id.Value, cancellationToken) is { } next)
        {
            if (chain.Count == LedgerService.MaxReversalChain)
            {
                await transaction.RollbackAsync(cancellationToken);
                return await RefuseAsync(message, tenantId, reversalType, reversalId, ChainTooLong, cancellationToken);
            }

            chain.Add(next);
        }

        var now = clock.UtcNow;
        try
        {
            var parts = new List<JournalPart>();
            if (chain.Count % 2 == 0)
            {
                // Reversed by hand: the original does not count now. Undo that first, exactly as a hand reversal would, but never on a
                // date before the hand reversal itself: until that date the original still counts, and the entry below alone takes it back.
                var last = chain[^1];
                var undone = last.Reverse(
                    date > last.Date ? date : last.Date,
                    now,
                    PostingTexts.Reversal(language, last.Description, last.SourceEventId));
                parts.Add(await MirroredAsync(undone, last, cancellationToken));
            }

            var text = PostingTexts.Reversal(language, original.Description, original.SourceEventId);
            var reversal = original.Reverse(date, now, text, reversalType, reversalId, linked: chain.Count == 1);
            parts.Add(await MirroredAsync(reversal, original, cancellationToken));
            foreach (var part in parts)
            {
                await outbox.PublishAsync(new JournalEntryPosted(part.Entry.Id.Value, tenantId, tenant.UserId));
            }

            await journal.WriteAsync(parts, cancellationToken);

            // The flush commits this transaction.
            await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateException exception) when (SourceTaken(exception))
        {
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
        }

        // A concurrent delivery of the same event won: one booking, and both deliveries succeed. Otherwise somebody reversed a link of
        // the chain by hand in between, so what was read above no longer holds; the retry reads the chain again.
        return await FindAsync(reversalType, reversalId, cancellationToken) is not null
            ? Result.Success()
            : await RefuseAsync(message, tenantId, reversalType, reversalId, ReversalConflict, cancellationToken);
    }

    private Task<JournalEntry?> FindAsync(string sourceType, Guid sourceEventId, CancellationToken cancellationToken) =>
        db.JournalEntries.AsNoTracking().FirstOrDefaultAsync(
            entry => entry.SourceType == sourceType && entry.SourceEventId == sourceEventId,
            cancellationToken);

    /// <summary>An entry with the stored lines of the one it reverses, debit and credit swapped.</summary>
    private async Task<JournalPart> MirroredAsync(JournalEntry reversal, JournalEntry reversed, CancellationToken cancellationToken)
    {
        var lines = await db.JournalLines.AsNoTracking()
            .Where(line => line.EntryId == reversed.Id)
            .OrderBy(line => line.LineNo)
            .ToListAsync(cancellationToken);

        return new JournalPart(reversal, [.. lines.Select(line => line.ToLine().Mirror())]);
    }

    private static readonly Error OriginalNotBooked = new(
        "ledger.original_not_booked",
        "The original record is not booked yet. Book the original record first, then retry this one.");

    private static readonly Error ChainTooLong = new(
        "ledger.reversal_chain_too_long",
        "The entries of the original were reversed by hand too many times. Retrying will not help; leave it for the accountant.");

    private static readonly Error ReversalConflict = new(
        "ledger.reversal_conflict",
        "Another entry for the original was made at the same moment. Retry this one.");

    /// <summary>The lines of the entry an opening movement was posted with; none while it is not posted.</summary>
    private async Task<IReadOnlyList<JournalLine>> OpeningLinesAsync(Guid? movementId, CancellationToken cancellationToken)
    {
        var entry = await db.JournalEntries.AsNoTracking()
            .FirstOrDefaultAsync(
                entity => entity.SourceType == PostingRules.InventoryOpening && entity.SourceEventId == movementId,
                cancellationToken);
        if (entry is null)
        {
            return [];
        }

        var lines = await db.JournalLines.AsNoTracking()
            .Where(line => line.EntryId == entry.Id)
            .OrderBy(line => line.LineNo)
            .ToListAsync(cancellationToken);
        return [.. lines.Select(line => line.ToLine())];
    }

    /// <summary>Records the refusal for the accountant and completes the message: retrying the same mapping cannot succeed.</summary>
    private async Task<Result> RefuseAsync<TEvent>(
        TEvent message,
        TenantId tenantId,
        string sourceType,
        Guid sourceEventId,
        Error error,
        CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        var payload = LedgerPayload.Serialize(message!);
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var existing = await db.PostingFailures
                .FirstOrDefaultAsync(
                    failure => failure.SourceType == sourceType && failure.SourceEventId == sourceEventId,
                    cancellationToken);
            if (existing is null)
            {
                db.PostingFailures.Add(PostingFailure.Create(
                    tenantId,
                    sourceType,
                    sourceEventId,
                    payload,
                    error.Code,
                    error.Message,
                    clock.UtcNow));
            }
            else
            {
                existing.Rewrite(error.Code, error.Message);
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // A concurrent delivery recorded the same refusal; the row is there, which is all the accountant needs.
            db.ChangeTracker.Clear();
        }

        LogRefusal(logger, sourceType, sourceEventId, tenantId.Value, error.Code);
        return Result.Failure(error);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ledger refused {SourceType} {SourceEventId} for tenant {TenantId}: {Code}")]
    private static partial void LogRefusal(ILogger logger, string sourceType, Guid sourceEventId, Guid tenantId, string code);

    private static bool SourceTaken(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: "ux_journal_entries_source",
        };

    private static bool ChartRowTaken(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: "ux_accounts_tenant_code" or "ux_account_roles_tenant_role",
        };
}
