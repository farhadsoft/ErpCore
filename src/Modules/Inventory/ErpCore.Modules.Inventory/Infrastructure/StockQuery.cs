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

        // The kinds the ledger never posts itself: a transfer nets to zero inside one company, a count adjustment does not, and that
        // remaining value is the difference a report explains instead of reporting as an error.
        var notPosted = await movements
            .Where(movement => movement.Kind == StockMovementKinds.Transfer || movement.Kind == StockMovementKinds.CountAdjustment)
            .SumAsync(movement => movement.TotalCost, cancellationToken);

        // The movements the ledger's stock rule should have posted: a receipt or issue that did not come from a sales document and that
        // carried a cost. The rule posts nothing for a zero-value movement (free goods, an issue off a zero-cost balance) and the
        // ledger writes no entry for an empty posting, so counting one here would show a posting in flight forever.
        var postable = await movements
            .Where(movement => (movement.Kind == StockMovementKinds.Receipt || movement.Kind == StockMovementKinds.Issue)
                && movement.TotalCost != 0m
                && (movement.SourceKey == null || !movement.SourceKey.StartsWith("sales:")))
            .Select(movement => new { movement.Id, movement.TotalCost })
            .ToListAsync(cancellationToken);

        return new StockAsOfReport(
            rows,
            new Money(rows.Sum(row => row.Value.Amount), currency),
            new Money(notPosted, currency),
            [.. postable.Select(movement => new PostableMovement(movement.Id.Value, movement.TotalCost))]);
    }

    private async Task<Currency> BaseCurrencyAsync(CancellationToken cancellationToken) =>
        (await profiles.GetCurrentAsync(cancellationToken)
            ?? throw new InvalidOperationException("A stock balance is read inside a company.")).BaseCurrency;
}
