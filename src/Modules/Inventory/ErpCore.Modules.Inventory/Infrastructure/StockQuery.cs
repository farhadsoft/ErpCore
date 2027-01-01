using System.Data;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// The balances readers ask for. <see cref="GetBalanceAsync"/> is the current balance row; <see cref="AsOfAsync"/> is the report's:
/// the movements up to a date, summed, or the kept balances without the movements after it (<see cref="KeptBalances"/> decides), which
/// is the same number by the costing invariant and correct for a past date.
/// </summary>
internal sealed class StockQuery(
    InventoryDbContext db, ITenantProfileQuery profiles, IProductCharacteristics characteristics, KeptBalances kept)
    : IStockQuery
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

    public Task<StockAsOfReport> AsOfAsync(DateOnly asOf, CancellationToken cancellationToken) =>
        AsOfAsync(asOf, byProduct: false, cancellationToken);

    public Task<StockAsOfReport> AsOfByProductAsync(DateOnly asOf, CancellationToken cancellationToken) =>
        AsOfAsync(asOf, byProduct: true, cancellationToken);

    private async Task<StockAsOfReport> AsOfAsync(DateOnly asOf, bool byProduct, CancellationToken cancellationToken)
    {
        // Plan I: bound a report read so a runaway query is cancelled, not left holding a connection.
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        var currency = await BaseCurrencyAsync(cancellationToken);

        // The reads below are one picture: at read committed, a receipt committed between the movement sums and the goods on the
        // way would be in one and not the other, and the company's value would be short or counted twice.
        await using var snapshot = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken)
            : null;

        var fromBalances = kept.Reach(asOf);
        var amounts = Amounts(asOf, fromBalances);
        var rows = byProduct
            ? (await amounts
                .GroupBy(amount => amount.ProductId)
                .Select(group => new { ProductId = group.Key, Quantity = group.Sum(amount => amount.Quantity), Value = group.Sum(amount => amount.Value) })
                .ToListAsync(cancellationToken))
                .ConvertAll(total => new StockAsOfRow(null, total.ProductId, total.Quantity, new Money(total.Value, currency)))
            : (await amounts
                .GroupBy(amount => new { amount.WarehouseId, amount.ProductId })
                .Select(group => new
                {
                    group.Key.WarehouseId,
                    group.Key.ProductId,
                    Quantity = group.Sum(amount => amount.Quantity),
                    Value = group.Sum(amount => amount.Value),
                })
                .ToListAsync(cancellationToken))
                .ConvertAll(total => new StockAsOfRow(
                    total.WarehouseId.Value, total.ProductId, total.Quantity, new Money(total.Value, currency)));

        // Sent and not yet arrived: in no warehouse's rows, still the company's. The sent movement took the cost out and nothing has
        // put it back, so it is added to the value.
        var (onTheWay, onTheWayApart) = await OnTheWayAsync(asOf, currency, cancellationToken);
        var onTheWayValue = onTheWay.Sum(row => row.Value.Amount);

        // What of the rows is of a series or not New: every writer puts on the movement what it puts on the part of the balance, so
        // either of the two splits a past date as well.
        var newState = kept.NewState;
        var apart = (await ApartAmounts(asOf, fromBalances, newState)
            .GroupBy(part => new { part.WarehouseId, part.ProductId, part.CharacteristicId, part.StateId })
            .Select(group => new
            {
                group.Key.WarehouseId,
                group.Key.ProductId,
                group.Key.CharacteristicId,
                group.Key.StateId,
                Quantity = group.Sum(part => part.Quantity),
            })
            .Where(part => part.Quantity != 0m)
            .ToListAsync(cancellationToken))
            .ConvertAll(part => (
                part.WarehouseId, part.ProductId, part.CharacteristicId,
                StateId: part.StateId == newState ? (StockStateId?)null : part.StateId, part.Quantity));
        var name = await StockPartNames.LoadAsync(
            db,
            characteristics,
            [.. apart.Select(part => (part.CharacteristicId, part.StateId))
                .Concat(onTheWayApart.Select(part => (part.CharacteristicId, part.StateId)))],
            cancellationToken);
        var parts = apart
            .Select(part => new StockAsOfPart(
                part.WarehouseId.Value, part.ProductId, name(part.CharacteristicId, part.StateId, part.Quantity)))
            .ToList();
        var onTheWayParts = onTheWayApart.ToLookup(part => part.Key);
        onTheWay =
        [
            .. onTheWay.Select(row => onTheWayParts[row.Key].Any()
                ? row with { Parts = [.. onTheWayParts[row.Key].Select(part => name(part.CharacteristicId, part.StateId, part.Quantity))] }
                : row),
        ];

        return new StockAsOfReport(
            rows,
            new Money(rows.Sum(row => row.Value.Amount) + onTheWayValue, currency),
            onTheWay,
            parts.Count == 0 ? null : parts);
    }

    public async Task<StockBooks> BooksAsOfAsync(DateOnly asOf, DateTimeOffset? recordedSince, CancellationToken cancellationToken)
    {
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        var currency = await BaseCurrencyAsync(cancellationToken);

        // One picture, as in AsOfAsync: the value and the movements it is made of.
        await using var snapshot = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken)
            : null;

        var movements = MovementsUpTo(asOf);

        // Beside the whole value, the kind the ledger never posts itself: a transfer nets to zero inside one company.
        var totals = await movements
            .GroupBy(_ => 1)
            .Select(company => new
            {
                Value = company.Sum(movement => movement.TotalCost),
                Transfers = company.Sum(movement => movement.Kind == StockMovementKinds.Transfer ? movement.TotalCost : 0m),
            })
            .SingleOrDefaultAsync(cancellationToken);

        // The movements the ledger's stock rule should have posted: a receipt, receipt cancellation, issue, opening or its cancellation
        // that did not come from a sales document and that carried a cost. The rule posts nothing for a zero-value movement (free goods,
        // an issue off a zero-cost balance) and the ledger writes no entry for an empty posting, so counting one here would show a posting
        // in flight forever.
        var postable = movements
            .Where(movement => (movement.Kind == StockMovementKinds.Receipt || movement.Kind == StockMovementKinds.ReceiptCancel
                    || movement.Kind == StockMovementKinds.Issue
                    || movement.Kind == StockMovementKinds.Opening || movement.Kind == StockMovementKinds.OpeningCancel)
                && movement.TotalCost != 0m
                && (movement.SourceKey == null || !movement.SourceKey.StartsWith("sales:")));
        var named = recordedSince is { } since
            ? await RecordedSinceAsync(postable, since, cancellationToken)
            : await NamedAsync(postable, cancellationToken);

        // The sales documents whose movements carried a cost: the ledger books it with the document's own entry.
        var sold = await movements
            .Where(movement => recordedSince == null || movement.OccurredAt >= recordedSince)
            .Where(movement => movement.SourceKey != null && movement.SourceKey.StartsWith("sales:"))
            .GroupBy(movement => movement.SourceKey!)
            .Where(group => group.Sum(movement => movement.TotalCost) != 0m)
            .Select(group => group.Key)
            .ToListAsync(cancellationToken);

        // Counts are listed apart from the postable movements: one recorded before counts were posted has no entry and never will.
        var counts = await movements
            .Where(movement => movement.Kind == StockMovementKinds.CountAdjustment && movement.TotalCost != 0m)
            .Select(movement => new { movement.Id, movement.TotalCost, movement.OccurredAt })
            .ToListAsync(cancellationToken);

        // The goods on the way are the company's, so they are in the value and no longer among what the ledger never posts.
        var (onTheWay, _) = await OnTheWayAsync(asOf, currency, cancellationToken);
        var onTheWayValue = onTheWay.Sum(row => row.Value.Amount);

        return new StockBooks(
            new Money((totals?.Value ?? 0m) + onTheWayValue, currency),
            new Money((totals?.Transfers ?? 0m) + onTheWayValue, currency),
            named,
            [.. counts.Select(movement => new CountMovement(movement.Id.Value, movement.TotalCost, movement.OccurredAt))],
            // sales:invoice:{id} and sales:credit:{id}. A key typed by hand, before such keys were refused, may name no document.
            [.. sold.Select(key => Guid.TryParse(key.AsSpan(key.LastIndexOf(':') + 1), out var id) ? id : (Guid?) null).OfType<Guid>()]);
    }

    public async Task<StockSummary> SummaryAsOfAsync(DateOnly asOf, CancellationToken cancellationToken)
    {
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        var currency = await BaseCurrencyAsync(cancellationToken);

        // One picture, as in AsOfAsync: a transfer sent between the two reads would be missing from both or counted twice.
        await using var snapshot = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken)
            : null;

        // Goods in no state are New, which may be sold. A state that cannot be read counts as not sellable, as in StockPartNames.
        var sellable = await db.States.AsNoTracking()
            .Where(state => state.CanBeSold)
            .Select(state => (StockStateId?) state.Id)
            .ToListAsync(cancellationToken);
        var (value, outOfStock) = kept.Reach(asOf)
            ? await SummaryFromBalancesAsync(asOf, sellable, cancellationToken)
            : await SummaryFromMovementsAsync(asOf, sellable, cancellationToken);

        var (onTheWay, _) = await OnTheWayAsync(asOf, currency, cancellationToken);
        return new StockSummary(new Money(value + onTheWay.Sum(row => row.Value.Amount), currency), outOfStock, onTheWay);
    }

    private async Task<(decimal Value, int OutOfStock)> SummaryFromMovementsAsync(
        DateOnly asOf, List<StockStateId?> sellable, CancellationToken cancellationToken)
    {
        var totals = await MovementsUpTo(asOf)
            .GroupBy(movement => movement.ProductId)
            .Select(product => new
            {
                Value = product.Sum(movement => movement.TotalCost),
                Sellable = product.Sum(movement =>
                    movement.StateId == null || sellable.Contains(movement.StateId)
                        ? movement.Quantity
                        : 0m),
            })
            .GroupBy(_ => 1)
            .Select(company => new
            {
                Value = company.Sum(product => product.Value),
                OutOfStock = company.Count(product => product.Sellable <= 0m),
            })
            .SingleOrDefaultAsync(cancellationToken);
        return (totals?.Value ?? 0m, totals?.OutOfStock ?? 0);
    }

    private async Task<(decimal Value, int OutOfStock)> SummaryFromBalancesAsync(
        DateOnly asOf, List<StockStateId?> sellable, CancellationToken cancellationToken)
    {
        var newState = kept.NewState;
        var value = await Amounts(asOf, fromBalances: true).SumAsync(amount => amount.Value, cancellationToken);
        var notSellable = ApartAmounts(asOf, fromBalances: true, newState)
            .Where(part => part.StateId != newState && !sellable.Contains(part.StateId))
            .Select(part => new { part.ProductId, Quantity = -part.Quantity });
        var empty = await Amounts(asOf, fromBalances: true)
            .Select(amount => new { amount.ProductId, amount.Quantity })
            .Concat(notSellable)
            .GroupBy(amount => amount.ProductId)
            .Where(product => product.Sum(amount => amount.Quantity) <= 0m)
            .Select(product => product.Key)
            .ToArrayAsync(cancellationToken);
        if (empty.Length == 0)
        {
            return (value, 0);
        }

        // Out of stock is what moved and is gone. A balance is there too for a product that first moved after the date, or that was only
        // counted at nothing.
        var outOfStock = await db.Database.SqlQuery<Guid>($"SELECT unnest({empty}) AS \"Value\"")
            .CountAsync(product => MovementsUpTo(asOf).Any(movement => movement.ProductId == product), cancellationToken);
        return (value, outOfStock);
    }

    /// <summary>
    /// The movements of the days up to <paramref name="asOf"/>. A movement belongs to its stored date, the company's, which is the date
    /// the ledger posts it on. One recorded before the date was stored belongs to the UTC day of occurred_at, as its ledger entry does.
    /// </summary>
    private IQueryable<StockMovement> MovementsUpTo(DateOnly asOf)
    {
        var cutoff = new DateTimeOffset(asOf.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        return db.Movements.AsNoTracking().Where(movement => movement.MovementDate <= asOf
            || (movement.MovementDate == null && movement.OccurredAt < cutoff));
    }

    /// <summary>
    /// The movements recorded from a moment on. An opening carries the day it stands for as its time, and so does its cancellation:
    /// when each was recorded is on the document, as in <see cref="StockJournalDue"/>.
    /// </summary>
    private async Task<IReadOnlyList<PostableMovement>> RecordedSinceAsync(
        IQueryable<StockMovement> postable, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var openings = await db.Documents.AsNoTracking()
            .Where(document => document.Kind == StockMovementKinds.Opening
                && (document.PostedAt >= since || document.CancelledAt >= since))
            .Select(document => new { document.Id, document.PostedAt, document.CancelledAt, document.ReversalDocumentId })
            .ToListAsync(cancellationToken);
        var ids = openings.Where(document => document.PostedAt >= since).Select(document => document.Id.Value)
            .Concat(openings.Where(document => document.CancelledAt >= since).Select(document => document.ReversalDocumentId).OfType<Guid>())
            .ToList();

        var named = new List<PostableMovement>(await NamedAsync(
            postable.Where(movement => movement.OccurredAt >= since
                && movement.Kind != StockMovementKinds.Opening && movement.Kind != StockMovementKinds.OpeningCancel),
            cancellationToken));
        if (ids.Count > 0)
        {
            named.AddRange(await NamedAsync(
                postable.Where(movement => ids.Contains(movement.DocumentId)
                    && (movement.Kind == StockMovementKinds.Opening || movement.Kind == StockMovementKinds.OpeningCancel)),
                cancellationToken));
        }

        return named;
    }

    private static async Task<IReadOnlyList<PostableMovement>> NamedAsync(
        IQueryable<StockMovement> movements, CancellationToken cancellationToken)
    {
        var rows = await movements
            .Select(movement => new { movement.Id, movement.TotalCost })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(movement => new PostableMovement(movement.Id.Value, movement.TotalCost))];
    }

    /// <summary>The movements <see cref="MovementsUpTo"/> leaves out: every movement is in exactly one of the two.</summary>
    private IQueryable<StockMovement> MovementsAfter(DateOnly asOf)
    {
        var cutoff = new DateTimeOffset(asOf.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        return db.Movements.AsNoTracking().Where(movement => movement.MovementDate > asOf
            || (movement.MovementDate == null && movement.OccurredAt >= cutoff));
    }

    /// <summary>What adds up to the stock at the end of <paramref name="asOf"/>: every movement until then, or the balances less every movement since.</summary>
    private IQueryable<StockAmount> Amounts(DateOnly asOf, bool fromBalances) => fromBalances
        ? db.Balances.AsNoTracking()
            .Select(balance => new StockAmount
            {
                WarehouseId = balance.WarehouseId, ProductId = balance.ProductId, Quantity = balance.Quantity, Value = balance.TotalCost,
            })
            .Concat(MovementsAfter(asOf).Select(movement => new StockAmount
            {
                WarehouseId = movement.WarehouseId, ProductId = movement.ProductId, Quantity = -movement.Quantity, Value = -movement.TotalCost,
            }))
        : MovementsUpTo(asOf).Select(movement => new StockAmount
        {
            WarehouseId = movement.WarehouseId, ProductId = movement.ProductId, Quantity = movement.Quantity, Value = movement.TotalCost,
        });

    /// <summary>
    /// The same for the goods of a series or not New. New is no state on a movement and <paramref name="newState"/> on a part of a
    /// balance; here it is <paramref name="newState"/> in both.
    /// </summary>
    private IQueryable<ApartAmount> ApartAmounts(DateOnly asOf, bool fromBalances, StockStateId newState)
    {
        var movements = (fromBalances ? MovementsAfter(asOf) : MovementsUpTo(asOf))
            .Where(movement => movement.StateId != null || movement.CharacteristicId != null);
        return fromBalances
            ? db.BalanceParts.AsNoTracking()
                .Where(part => part.StateId != newState || part.CharacteristicId != null)
                .Select(part => new ApartAmount
                {
                    WarehouseId = part.WarehouseId, ProductId = part.ProductId, CharacteristicId = part.CharacteristicId,
                    StateId = part.StateId, Quantity = part.Quantity,
                })
                .Concat(movements.Select(movement => new ApartAmount
                {
                    WarehouseId = movement.WarehouseId, ProductId = movement.ProductId, CharacteristicId = movement.CharacteristicId,
                    StateId = movement.StateId ?? newState, Quantity = -movement.Quantity,
                }))
            : movements.Select(movement => new ApartAmount
            {
                WarehouseId = movement.WarehouseId, ProductId = movement.ProductId, CharacteristicId = movement.CharacteristicId,
                StateId = movement.StateId ?? newState, Quantity = movement.Quantity,
            });
    }

    /// <summary>One amount of a sum of stock.</summary>
    private sealed class StockAmount
    {
        public WarehouseId WarehouseId { get; init; }

        public Guid ProductId { get; init; }

        public decimal Quantity { get; init; }

        public decimal Value { get; init; }
    }

    private sealed class ApartAmount
    {
        public WarehouseId WarehouseId { get; init; }

        public Guid ProductId { get; init; }

        public Guid? CharacteristicId { get; init; }

        public StockStateId StateId { get; init; }

        public decimal Quantity { get; init; }
    }

    /// <summary>
    /// The goods on the way at the end of <paramref name="asOf"/>: of each transfer sent by then, what the actions dated by then had
    /// not closed. Only documents that are open today, or were closed or changed later than the date, can have any.
    /// </summary>
    private async Task<(List<StockOnTheWayRow> Rows, List<SentPart> Apart)> OnTheWayAsync(
        DateOnly asOf, Currency currency, CancellationToken cancellationToken)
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
            return ([], []);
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
        var apart = new List<SentPart>();
        void Apart(StockOnTheWayKey key, StockMovement movement, decimal quantity)
        {
            if (movement.StateId != null || movement.CharacteristicId != null)
            {
                apart.Add(new SentPart(key, movement.CharacteristicId, movement.StateId, quantity));
            }
        }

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
                var back = new StockOnTheWayKey(source, movement.ProductId, GoingBack: true);
                parts.Add((back, progress.GoingBack, backCost));
                Apart(back, movement, progress.GoingBack);
            }

            if (open > progress.GoingBack)
            {
                var to = new StockOnTheWayKey(target, movement.ProductId, GoingBack: false);
                parts.Add((to, open - progress.GoingBack, cost - closedCost - backCost));
                Apart(to, movement, open - progress.GoingBack);
            }
        }

        return (
        [
            .. parts.GroupBy(part => part.Key)
                .Select(group => new StockOnTheWayRow(
                    group.Key,
                    group.Sum(part => part.Quantity),
                    new Money(group.Sum(part => part.Cost), currency))),
        ],
        apart);
    }

    /// <summary>Goods of a series or not New on a line of a transfer that is still on the way.</summary>
    private sealed record SentPart(StockOnTheWayKey Key, Guid? CharacteristicId, StockStateId? StateId, decimal Quantity);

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
