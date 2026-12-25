using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// The balances readers ask for. <see cref="GetBalanceAsync"/> is the current balance row; <see cref="AsOfAsync"/> is the report's:
/// the movements up to a date, summed, which is the same number by the costing invariant and correct for a past date.
/// </summary>
internal sealed class StockQuery(InventoryDbContext db, ITenantProfileQuery profiles) : IStockQuery
{
    public async Task<StockBalanceDto> GetBalanceAsync(Guid warehouseId, Guid productId, CancellationToken cancellationToken)
    {
        var currency = await BaseCurrencyAsync(cancellationToken);
        var balance = await db.Balances
            .AsNoTracking()
            .FirstOrDefaultAsync(
                entity => entity.WarehouseId == new WarehouseId(warehouseId) && entity.ProductId == productId,
                cancellationToken);

        var state = balance?.State ?? StockBalanceState.Empty;
        return new StockBalanceDto(
            state.Quantity,
            new Money(state.AverageUnitCost, currency),
            new Money(state.TotalCost, currency));
    }

    public async Task<StockAsOfReport> AsOfAsync(DateOnly asOf, CancellationToken cancellationToken)
    {
        // Plan I: bound a report read so a runaway query is cancelled, not left holding a connection.
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        var currency = await BaseCurrencyAsync(cancellationToken);

        // A movement belongs to its stored date, the company's, which is the date the ledger posts it on. One recorded before the
        // date was stored belongs to the UTC day of occurred_at, as its ledger entry does.
        var cutoff = new DateTimeOffset(asOf.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var movements = db.Movements.AsNoTracking().Where(movement => movement.MovementDate <= asOf
            || (movement.MovementDate == null && movement.OccurredAt < cutoff));

        var totals = await movements
            .GroupBy(movement => new { movement.WarehouseId, movement.ProductId })
            .Select(group => new
            {
                group.Key.WarehouseId,
                group.Key.ProductId,
                Quantity = group.Sum(movement => movement.Quantity),
                Value = group.Sum(movement => movement.TotalCost),
            })
            .ToListAsync(cancellationToken);

        var rows = new List<StockAsOfRow>(totals.Count);
        foreach (var total in totals)
        {
            rows.Add(new StockAsOfRow(total.WarehouseId.Value, total.ProductId, total.Quantity, new Money(total.Value, currency)));
        }

        // The kind the ledger never posts itself: a transfer nets to zero inside one company.
        var notPosted = await movements
            .Where(movement => movement.Kind == StockMovementKinds.Transfer)
            .SumAsync(movement => movement.TotalCost, cancellationToken);

        // The movements the ledger's stock rule should have posted: a receipt, issue, opening or its cancellation that did not come from a sales document and that
        // carried a cost. The rule posts nothing for a zero-value movement (free goods, an issue off a zero-cost balance) and the
        // ledger writes no entry for an empty posting, so counting one here would show a posting in flight forever.
        var postable = await movements
            .Where(movement => (movement.Kind == StockMovementKinds.Receipt || movement.Kind == StockMovementKinds.Issue
                    || movement.Kind == StockMovementKinds.Opening || movement.Kind == StockMovementKinds.OpeningCancel)
                && movement.TotalCost != 0m
                && (movement.SourceKey == null || !movement.SourceKey.StartsWith("sales:")))
            .Select(movement => new { movement.Id, movement.TotalCost })
            .ToListAsync(cancellationToken);

        // Counts are listed apart from the postable movements: one recorded before counts were posted has no entry and never will.
        var counts = await movements
            .Where(movement => movement.Kind == StockMovementKinds.CountAdjustment && movement.TotalCost != 0m)
            .Select(movement => new { movement.Id, movement.TotalCost, movement.OccurredAt })
            .ToListAsync(cancellationToken);

        // Sent and not yet arrived: in no warehouse's rows, still the company's. The sent movement took the cost out and nothing has
        // put it back, so it is added to the value and no longer counts among what the ledger never posts.
        var onTheWay = await OnTheWayAsync(asOf, currency, cancellationToken);
        var onTheWayValue = onTheWay.Sum(row => row.Value.Amount);

        return new StockAsOfReport(
            rows,
            new Money(rows.Sum(row => row.Value.Amount) + onTheWayValue, currency),
            new Money(notPosted + onTheWayValue, currency),
            [.. postable.Select(movement => new PostableMovement(movement.Id.Value, movement.TotalCost))],
            [.. counts.Select(movement => new CountMovement(movement.Id.Value, movement.TotalCost, movement.OccurredAt))],
            onTheWay);
    }

    /// <summary>
    /// The goods on the way at the end of <paramref name="asOf"/>: of each transfer sent by then, what the actions dated by then had
    /// not closed. Only documents that are open today, or were closed or changed later than the date, can have any.
    /// </summary>
    private async Task<List<StockOnTheWayRow>> OnTheWayAsync(DateOnly asOf, Currency currency, CancellationToken cancellationToken)
    {
        var documents = await db.Documents.AsNoTracking()
            .Where(document => document.TransitState != null
                && document.DocumentDate <= asOf
                && (document.TransitState == StockTransitStates.Open
                    || db.TransferReceipts.Any(receipt => receipt.DocumentId == document.Id && receipt.ReceiptDate > asOf)))
            .Select(document => new { document.Id, document.WarehouseId, document.TargetWarehouseId })
            .ToListAsync(cancellationToken);
        if (documents.Count == 0)
        {
            return [];
        }

        var ids = documents.Select(document => document.Id).ToList();
        var movementDocumentIds = ids.Select(id => id.Value).ToList();
        var sent = await db.Movements.AsNoTracking()
            .Where(movement => movementDocumentIds.Contains(movement.DocumentId)
                && movement.Kind == StockMovementKinds.Transfer
                && movement.Quantity < 0m)
            .ToListAsync(cancellationToken);
        var done = await (
                from row in db.TransferReceiptLines.AsNoTracking()
                join receipt in db.TransferReceipts.AsNoTracking() on row.ReceiptId equals receipt.Id
                where ids.Contains(receipt.DocumentId) && receipt.ReceiptDate <= asOf && row.SentMovementId != null
                select new { row.SentMovementId, row.Outcome, row.Quantity })
            .ToListAsync(cancellationToken);
        var byLine = done.ToLookup(row => row.SentMovementId!.Value, row => (row.Outcome, row.Quantity));
        var ends = documents.ToDictionary(
            document => document.Id.Value,
            document => (Source: document.WarehouseId.Value, Target: document.TargetWarehouseId!.Value.Value));

        var parts = new List<(StockOnTheWayKey Key, decimal Quantity, decimal Cost)>();
        foreach (var movement in sent)
        {
            var quantity = -movement.Quantity;
            var cost = -movement.TotalCost;
            var progress = SentLineProgress.Of(byLine[movement.Id]);
            var open = quantity - progress.Closed;
            if (open == 0m)
            {
                continue;
            }

            // By running totals, as the actions book it: what is going back comes first, the rest is what never arrived.
            var closedCost = StockCosting.ClosedCost(cost, quantity, progress.Closed);
            var backCost = StockCosting.ClosedCost(cost, quantity, progress.Closed + progress.GoingBack) - closedCost;
            var (source, target) = ends[movement.DocumentId];
            if (progress.GoingBack > 0m)
            {
                parts.Add((new StockOnTheWayKey(source, movement.ProductId, GoingBack: true), progress.GoingBack, backCost));
            }

            if (open > progress.GoingBack)
            {
                parts.Add((
                    new StockOnTheWayKey(target, movement.ProductId, GoingBack: false),
                    open - progress.GoingBack,
                    cost - closedCost - backCost));
            }
        }

        return
        [
            .. parts.GroupBy(part => part.Key)
                .Select(group => new StockOnTheWayRow(
                    group.Key,
                    group.Sum(part => part.Quantity),
                    new Money(group.Sum(part => part.Cost), currency))),
        ];
    }

    public async Task<StockPartsCheck?> CheckPartsAsync(CancellationToken cancellationToken)
    {
        var switchedOn = await db.Settings.AnyAsync(settings => settings.UseStates, cancellationToken);
        if (!switchedOn && !await db.BalanceParts.AnyAsync(cancellationToken))
        {
            return null;
        }

        var mismatched = await db.BalanceParts
            .GroupBy(part => new { part.WarehouseId, part.ProductId })
            .Select(group => new { group.Key.WarehouseId, group.Key.ProductId, Quantity = group.Sum(part => part.Quantity) })
            .Join(
                db.Balances,
                parts => new { parts.WarehouseId, parts.ProductId },
                balance => new { balance.WarehouseId, balance.ProductId },
                (parts, balance) => new { Parts = parts.Quantity, Balance = balance.Quantity })
            .CountAsync(row => row.Parts != row.Balance, cancellationToken);
        return new StockPartsCheck(mismatched);
    }

    private async Task<Currency> BaseCurrencyAsync(CancellationToken cancellationToken) =>
        (await profiles.GetCurrentAsync(cancellationToken)
            ?? throw new InvalidOperationException("A stock balance is read inside a company.")).BaseCurrency;
}
