using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.Modules.Ledger.Contracts;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// The stock movements the journal should have: the ones <see cref="StockQuery.AsOfAsync"/> calls postable, and the counts. A transfer
/// nets to zero, a sale's movement is booked by its invoice, and one that carried no cost posts nothing.
/// </summary>
internal sealed class StockJournalDue(InventoryDbContext db) : IJournalDueQuery
{
    public async Task<IReadOnlyList<JournalDue>> DueAsync(DateTimeOffset? from, DateTimeOffset before, CancellationToken cancellationToken)
    {
        // Plan I: bound the read so a runaway query is cancelled, not left holding a connection.
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        var due = await OpeningsAsync(from, before, cancellationToken);

        var moved = await db.Movements.AsNoTracking()
            .Where(movement => (movement.Kind == StockMovementKinds.Receipt
                    || movement.Kind == StockMovementKinds.ReceiptCancel
                    || movement.Kind == StockMovementKinds.Issue)
                && movement.TotalCost != 0m
                && (movement.SourceKey == null || !movement.SourceKey.StartsWith("sales:"))
                && movement.OccurredAt < before
                && (from == null || movement.OccurredAt >= from))
            .Select(movement => new { movement.Id, movement.DocumentId, movement.OccurredAt })
            .ToListAsync(cancellationToken);
        var documentIds = moved.Select(movement => new StockDocumentId(movement.DocumentId)).Distinct().ToList();
        var numbers = await db.Documents.AsNoTracking()
            .Where(document => documentIds.Contains(document.Id))
            .ToDictionaryAsync(document => document.Id.Value, document => document.Number, cancellationToken);

        // A cancel's movements sit under the reversal document, which has no header: they carry the number of the receipt it took back.
        var reversed = await db.Documents.AsNoTracking()
            .Where(document => document.ReversalDocumentId != null && document.Kind == StockMovementKinds.Receipt)
            .Select(document => new { Reversal = document.ReversalDocumentId!.Value, document.Number })
            .ToListAsync(cancellationToken);
        foreach (var document in reversed)
        {
            numbers.TryAdd(document.Reversal, document.Number);
        }

        due.AddRange(moved.Select(movement => new JournalDue(
            typeof(StockMoved),
            LedgerSourceTypes.InventoryMovement,
            movement.Id.Value,
            movement.OccurredAt,
            numbers.GetValueOrDefault(movement.DocumentId))));

        // All of them, whatever `from` says: which counts are warned about depends on the oldest one the journal has.
        var counted = await db.Movements.AsNoTracking()
            .Where(movement => movement.Kind == StockMovementKinds.CountAdjustment
                && movement.TotalCost != 0m
                && movement.OccurredAt < before)
            .Select(movement => new { movement.Id, movement.DocumentId, movement.OccurredAt })
            .ToListAsync(cancellationToken);
        var countNumbers = counted.Count == 0
            ? []
            : await db.Counts.AsNoTracking()
                .Where(count => count.DocumentId != null)
                .ToDictionaryAsync(count => count.DocumentId!.Value, count => count.Number, cancellationToken);
        due.AddRange(counted.Select(movement => new JournalDue(
            typeof(StockMoved),
            LedgerSourceTypes.InventoryMovement,
            movement.Id.Value,
            movement.OccurredAt,
            countNumbers.GetValueOrDefault(movement.DocumentId),
            IsCount: true)));
        return due;
    }

    /// <summary>
    /// Opening stock carries the day it stands for as its movements' time, and so does its cancellation. When each was recorded is on
    /// the document: <c>posted_at</c>, and <c>cancelled_at</c> for the movements under its reversal's id.
    /// </summary>
    private async Task<List<JournalDue>> OpeningsAsync(DateTimeOffset? from, DateTimeOffset before, CancellationToken cancellationToken)
    {
        var documents = await db.Documents.AsNoTracking()
            .Where(document => document.Kind == StockMovementKinds.Opening
                && ((document.PostedAt < before && (from == null || document.PostedAt >= from))
                    || (document.CancelledAt < before && (from == null || document.CancelledAt >= from))))
            .Select(document => new { document.Id, document.Number, document.PostedAt, document.CancelledAt, document.ReversalDocumentId })
            .ToListAsync(cancellationToken);

        var recorded = new Dictionary<Guid, (DateTimeOffset At, string? Number)>();
        foreach (var document in documents)
        {
            if (document.PostedAt is { } posted && posted < before)
            {
                recorded[document.Id.Value] = (posted, document.Number);
            }

            if (document.CancelledAt is { } cancelled && cancelled < before && document.ReversalDocumentId is { } reversal)
            {
                recorded[reversal] = (cancelled, document.Number);
            }
        }

        if (recorded.Count == 0)
        {
            return [];
        }

        var ids = recorded.Keys.ToList();
        var movements = await db.Movements.AsNoTracking()
            .Where(movement => ids.Contains(movement.DocumentId)
                && (movement.Kind == StockMovementKinds.Opening || movement.Kind == StockMovementKinds.OpeningCancel)
                && movement.TotalCost != 0m)
            .Select(movement => new { movement.Id, movement.DocumentId })
            .ToListAsync(cancellationToken);
        return [.. movements.Select(movement => new JournalDue(
            typeof(StockMoved),
            LedgerSourceTypes.InventoryOpening,
            movement.Id.Value,
            recorded[movement.DocumentId].At,
            recorded[movement.DocumentId].Number))];
    }
}
