using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Reporting.Application;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Reporting.Infrastructure;

/// <summary>
/// Compares the company's stock with the ledger. Whether every movement and sale has its journal entry is asked in one of two ways that
/// give the same answer. The full way names the whole history. The short way asks only about what was recorded since the ledger last
/// proved all of it booked (<see cref="ILedgerBalanceQuery.PostedBefore"/>), and is taken only for today's stock of a company whose last
/// full check (<see cref="StockBooksCheck"/>) found nothing missing. The values are those of the whole stock in both.
/// </summary>
internal sealed class StockBooksComparison(
    IStockQuery stock,
    ILedgerBalanceQuery ledger,
    ITenantProfileQuery profiles,
    ITenantContext tenant,
    StockBooksStatus status,
    IClock clock)
{
    /// <summary>
    /// A document that stays without its entry holds the proven moment back. Further back than this, asking by document takes longer than
    /// reading everything.
    /// </summary>
    internal static readonly TimeSpan Reach = TimeSpan.FromDays(31);

    private static readonly string[] MovementTypes = [LedgerSourceTypes.InventoryMovement, LedgerSourceTypes.InventoryOpening];

    private static readonly string[] SaleTypes = [LedgerSourceTypes.SalesInvoice, LedgerSourceTypes.SalesCreditNote];

    public async Task<ReconciliationView> CompareAsync(DateOnly asOf, CancellationToken cancellationToken)
    {
        // Asked before the movements are read: what is recorded meanwhile is then in what is read.
        var since = await ShortSinceAsync(asOf, cancellationToken);
        var books = await stock.BooksAsOfAsync(asOf, since, cancellationToken);
        var missing = await MissingAsync(books, asOf, byDocument: since is not null, cancellationToken);

        // Counts have their own rule, because one from before counts were posted must not read as in flight forever. A refused one
        // is neither: the failures banner shows it.
        var inFlight = clock.UtcNow - JournalDelay.Pending;
        var pending = missing.Documents.Count + missing.Counts.Count(movement => movement.OccurredAt > inFlight);
        var notPosted = books.NotPostedValue.Amount
            + missing.Counts.Where(movement => movement.OccurredAt <= inFlight).Sum(movement => movement.TotalCost);

        // The report's own figure: every movement counts, because a sales-driven issue is booked by its invoice's entry and a transfer
        // nets to zero. What the ledger has not booked yet is the pending count; what it never books is NotPostedToLedger.
        var turnover = await ledger.TurnoverAsync("inventory", null, asOf, cancellationToken);
        var ledgerBalance = turnover.Debit - turnover.Credit;
        var subLedger = books.Value.Amount;
        return new ReconciliationView(
            subLedger == ledgerBalance,
            subLedger,
            ledgerBalance,
            subLedger - ledgerBalance,
            pending,
            await ledger.UnresolvedFailureCountAsync(cancellationToken),
            notPosted,
            books.Value.Currency.Code,
            null);
    }

    /// <summary>
    /// How many movements and sales, counts apart, were recorded over <see cref="JournalDelay.Warning"/> ago and have neither an entry nor
    /// a recorded refusal. It always reads the whole history: this is what the short way is trusted by.
    /// </summary>
    public async Task<int> CountMissingAsync(CancellationToken cancellationToken)
    {
        var today = await profiles.TodayAsync(clock, cancellationToken);
        var recent = clock.UtcNow - JournalDelay.Warning;
        var missing = await MissingAsync(
            await stock.BooksAsOfAsync(today, null, cancellationToken), today, byDocument: false, cancellationToken);
        if (missing.Documents.Count == 0)
        {
            return 0;
        }

        // Read after the whole history, so whatever was recorded in between is in it and is not taken for missing.
        var late = await stock.BooksAsOfAsync(today, recent, cancellationToken);
        return missing.Documents
            .Except(late.PostableMovements.Select(movement => movement.Id))
            .Except(late.SalesDocuments)
            .Count();
    }

    private async Task<DateTimeOffset?> ShortSinceAsync(DateOnly asOf, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } company
            || !status.IsClean(company)
            || ledger.PostedBefore() is not { } posted
            || posted < clock.UtcNow - Reach)
        {
            return null;
        }

        // An entry that is there may be dated after a past date, and then the full way does not count it.
        return asOf >= await profiles.TodayAsync(clock, cancellationToken) ? posted : null;
    }

    private async Task<Missing> MissingAsync(
        StockBooks books, DateOnly asOf, bool byDocument, CancellationToken cancellationToken)
    {
        // An opening's entry has a source type of its own; its movements are as much stock movements as a receipt's.
        var posted = byDocument
            ? await ledger.PostedAmongAsync(
                MovementTypes,
                [.. books.PostableMovements.Select(movement => movement.Id), .. books.CountMovements.Select(movement => movement.Id)],
                asOf,
                cancellationToken)
            : await PostedAsync(MovementTypes, asOf, cancellationToken);
        var refused = await RefusedAsync(MovementTypes, cancellationToken);

        // A sale's cost is in its document's entry. Booked at any date counts: an entry dated after the report is not on its way.
        var booked = byDocument
            ? await ledger.PostedAmongAsync(SaleTypes, books.SalesDocuments, null, cancellationToken)
            : await PostedAsync(SaleTypes, null, cancellationToken);
        var refusedSales = await RefusedAsync(SaleTypes, cancellationToken);

        return new Missing(
            [
                .. books.PostableMovements.Select(movement => movement.Id).Where(id => !posted.Contains(id) && !refused.Contains(id)),
                .. books.SalesDocuments.Where(id => !booked.Contains(id) && !refusedSales.Contains(id)),
            ],
            [.. books.CountMovements.Where(movement => !posted.Contains(movement.Id) && !refused.Contains(movement.Id))]);
    }

    private async Task<IReadOnlySet<Guid>> PostedAsync(string[] sourceTypes, DateOnly? until, CancellationToken cancellationToken)
    {
        var ids = new HashSet<Guid>();
        foreach (var sourceType in sourceTypes)
        {
            ids.UnionWith(await ledger.PostedSourceIdsAsync(sourceType, null, until, cancellationToken));
        }

        return ids;
    }

    private async Task<HashSet<Guid>> RefusedAsync(string[] sourceTypes, CancellationToken cancellationToken)
    {
        var ids = new HashSet<Guid>();
        foreach (var sourceType in sourceTypes)
        {
            ids.UnionWith(await ledger.FailedSourceIdsAsync(sourceType, cancellationToken));
        }

        return ids;
    }

    /// <summary>What the journal neither has nor refused.</summary>
    private sealed record Missing(IReadOnlyList<Guid> Documents, IReadOnlyList<CountMovement> Counts);
}
