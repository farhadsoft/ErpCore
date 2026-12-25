using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Contracts;

/// <summary>The balances a reader asks for, for a posting or for a report.</summary>
public interface IStockQuery
{
    Task<StockBalanceDto> GetBalanceAsync(Guid warehouseId, Guid productId, CancellationToken cancellationToken);

    /// <summary>
    /// What was in stock at the end of <paramref name="asOf"/>, summed from the append-only movements rather than read from the current
    /// balances, so a past date reads what was true then. A movement belongs to the company's stored date, or the UTC day for a
    /// movement stored without one.
    /// </summary>
    Task<StockAsOfReport> AsOfAsync(DateOnly asOf, CancellationToken cancellationToken);

    /// <summary>
    /// Whether the parts of the balances by goods state (plan 58) add up to the balances, company-wide and as they are now. Null when
    /// the company has not switched goods states on and holds no part.
    /// </summary>
    Task<StockPartsCheck?> CheckPartsAsync(CancellationToken cancellationToken);
}

/// <summary>Where the balance and the costing rules meet: the quantity, the cost still in stock and the moving average unit cost.</summary>
public sealed record StockBalanceDto(decimal Quantity, Money AverageCost, Money TotalCost)
{
    public static StockBalanceDto Empty(Currency currency) =>
        new(0m, Money.Zero(currency), Money.Zero(currency));
}

/// <summary>
/// The stock of a company at one date. <see cref="Value"/> is what the company's goods cost: the sum of the movement costs, which
/// equals the balance table's total (<c>StockCostingTests</c> pins that invariant), plus the cost of the goods on the way
/// (<see cref="OnTheWay"/>), which are in no warehouse's <see cref="Rows"/>. <see cref="NotPostedValue"/> is the value of what the
/// ledger never posts itself — transfers, apart from the goods still on the way — so a report can tell a real difference from a
/// known one.
/// <see cref="CountMovements"/> are the count adjustments that carried a cost: the ledger posts them, but those recorded before it did
/// have no entry and never get one, so the report tells them from the ones still in flight by their time.
/// <see cref="PostableMovements"/> are the movements the ledger's stock rule should have posted (a warehouse receipt or issue that did
/// not come from a sales document); the reconciliation compares them with what the ledger has.
/// </summary>
public sealed record StockAsOfReport(
    IReadOnlyList<StockAsOfRow> Rows,
    Money Value,
    Money NotPostedValue,
    IReadOnlyList<PostableMovement> PostableMovements,
    IReadOnlyList<CountMovement> CountMovements,
    IReadOnlyList<StockOnTheWayRow> OnTheWay);

/// <summary>
/// What one row of goods on the way is: the warehouse they are going to, the product, and whether they are going back there, to the
/// sender, or are on their way to the receiver.
/// </summary>
public sealed record StockOnTheWayKey(Guid DestinationWarehouseId, Guid ProductId, bool GoingBack);

/// <summary>Goods of transfers sent in two steps that had arrived in no warehouse at the date, at the cost they were sent at.</summary>
public sealed record StockOnTheWayRow(StockOnTheWayKey Key, decimal Quantity, Money Value);

/// <summary><see cref="Mismatched"/> counts the products in a warehouse whose parts do not add up to the balance.</summary>
public sealed record StockPartsCheck(int Mismatched)
{
    public bool Matches => Mismatched == 0;
}

/// <summary>One warehouse's holding of one product at a date.</summary>
public sealed record StockAsOfRow(Guid WarehouseId, Guid ProductId, decimal Quantity, Money Value);

/// <summary>A movement the ledger's stock rule posts, with the signed cost it posts, so the reconciliation can subtract a pending one.</summary>
public sealed record PostableMovement(Guid Id, decimal TotalCost);

/// <summary>A count adjustment with a cost: its signed cost and the moment it was recorded.</summary>
public sealed record CountMovement(Guid Id, decimal TotalCost, DateTimeOffset OccurredAt);
