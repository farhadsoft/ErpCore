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
/// written, <see cref="JournalEntryPosted"/> goes through the outbox and the flush commits it all. The (source type, source event id)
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
    /// that cannot be found (another company's id, a draft) leaves the text without one. A retry of a failed payment posts the same way.
    /// </summary>
    public async Task<Result> PostPaymentAsync(PaymentRecorded message, CancellationToken cancellationToken)
    {
        var invoice = await invoices.GetAsync(message.InvoiceId, cancellationToken);
        return await PostAsync(
            message,
            PostingRules.Payment,
            message.PaymentId,
            (posted, chart, currency) => PostingRules.For(posted, chart, currency, invoice?.Number),
            cancellationToken);
    }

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
            // A chart imported before opening stock existed gets its account here, inside the transaction of the entry that needs it.
            IReadOnlyList<string> requiredRoles = message is StockMoved moved && PostingRules.IsOpening(moved.Kind)
                ? [ChartProvisioner.OpeningBalanceRole]
                : [];
            var chart = await charts.LoadAsync(profile.CountryCode, requiredRoles, cancellationToken);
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

            db.JournalEntries.Add(entry.Value);
            db.JournalLines.AddRange(posting.Value.Lines.Select((line, index) => JournalLineRow.From(tenantId, entry.Value.Id, index + 1, line)));

            await outbox.PublishAsync(new JournalEntryPosted(entry.Value.Id.Value, tenantId, tenant.UserId));
            try
            {
                // The flush saves the entry, its lines and the envelope, then commits this transaction.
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
