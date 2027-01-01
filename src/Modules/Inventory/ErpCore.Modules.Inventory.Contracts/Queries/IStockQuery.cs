using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Contracts;

/// <summary>The balances a reader asks for, for a posting or for a report.</summary>
public interface IStockQuery
{
    Task<StockBalanceDto> GetBalanceAsync(Guid warehouseId, Guid productId, CancellationToken cancellationToken);

    /// <summary>
    /// What was in stock at the end of <paramref name="asOf"/>, one row per warehouse and product, so a past date reads what was true
    /// then. It is the sum of the append-only movements up to the date, or the same figure reached from the kept balances. A movement
    /// belongs to the company's stored date, or the UTC day for a movement stored without one. A row may hold nothing.
    /// </summary>
    Task<StockAsOfReport> AsOfAsync(DateOnly asOf, CancellationToken cancellationToken);

    /// <summary>
    /// The same as <see cref="AsOfAsync"/> with one row per product, all warehouses added up in the database: its rows name no
    /// warehouse. The parts still do.
    /// </summary>
    Task<StockAsOfReport> AsOfByProductAsync(DateOnly asOf, CancellationToken cancellationToken);

    /// <summary>
    /// What a comparison of the stock at the end of <paramref name="asOf"/> with the ledger needs, over the same movements as
    /// <see cref="AsOfAsync"/>. It names every movement and sale the ledger should hold, so it is read apart from the rows.
    /// <paramref name="recordedSince"/> spares naming what is known to be booked: of the movements and sales only those recorded from
    /// that moment on are named, whatever their date. The values are always those of the whole stock, and the counts are always all named.
    /// </summary>
    Task<StockBooks> BooksAsOfAsync(DateOnly asOf, DateTimeOffset? recordedSince, CancellationToken cancellationToken);

    /// <summary>
    /// The company's stock at the end of <paramref name="asOf"/> in a few figures, added up in the database: the same value, goods on
    /// the way and products sold out as <see cref="AsOfAsync"/> gives, without its rows and without what only its reconciliation
    /// needs. For a reader that shows totals, the home page.
    /// </summary>
    Task<StockSummary> SummaryAsOfAsync(DateOnly asOf, CancellationToken cancellationToken);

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
/// The stock of a company at one date. <see cref="Parts"/> says how much of <see cref="Rows"/> is of a series or in a state other
/// than New (plan 58), and is null when none is. <see cref="Value"/> is what the company's goods cost: the sum of the movement costs, which
/// equals the balance table's total (<c>StockCostingTests</c> pins that invariant), plus the cost of the goods on the way
/// (<see cref="OnTheWay"/>), which are in no warehouse's <see cref="Rows"/>.
/// </summary>
public sealed record StockAsOfReport(
    IReadOnlyList<StockAsOfRow> Rows,
    Money Value,
    IReadOnlyList<StockOnTheWayRow> OnTheWay,
    IReadOnlyList<StockAsOfPart>? Parts = null);

/// <summary>
/// The stock of a company at one date as the ledger has to know it. <see cref="Value"/> is that of <see cref="StockAsOfReport"/>.
/// <see cref="NotPostedValue"/> is the value of what the ledger never posts itself — transfers, apart from the goods still on the way — so a
/// report can tell a real difference from a known one.
/// <see cref="CountMovements"/> are the count adjustments that carried a cost: the ledger posts them, but those recorded before it did
/// have no entry and never get one, so the report tells them from the ones still in flight by their time.
/// <see cref="PostableMovements"/> are the movements the ledger's stock rule should have posted (a warehouse receipt or issue that did
/// not come from a sales document); the reconciliation compares them with what the ledger has.
/// <see cref="SalesDocuments"/> are the invoices and credit notes whose movements carried a cost: the ledger books that cost with the
/// document's own entry, so the reconciliation waits for that entry.
/// </summary>
public sealed record StockBooks(
    Money Value,
    Money NotPostedValue,
    IReadOnlyList<PostableMovement> PostableMovements,
    IReadOnlyList<CountMovement> CountMovements,
    IReadOnlyList<Guid> SalesDocuments);

/// <summary>
/// The stock of a company at one date in totals. <see cref="Value"/> is that of <see cref="StockAsOfReport"/>, the goods on the way
/// included. <see cref="OutOfStockProducts"/> counts the products that ever moved and now hold nothing that may be sold, in all
/// warehouses together; goods on the way are in none of them. <see cref="OnTheWay"/> names no series and no state.
/// </summary>
public sealed record StockSummary(Money Value, int OutOfStockProducts, IReadOnlyList<StockOnTheWayRow> OnTheWay);

/// <summary>
/// What one row of goods on the way is: the warehouse they are going to, the product, and whether they are going back there, to the
/// sender, or are on their way to the receiver.
/// </summary>
public sealed record StockOnTheWayKey(Guid DestinationWarehouseId, Guid ProductId, bool GoingBack);

/// <summary>Goods of transfers sent in two steps that had arrived in no warehouse at the date, at the cost they were sent at.</summary>
public sealed record StockOnTheWayRow(
    StockOnTheWayKey Key,
    decimal Quantity,
    Money Value,
    IReadOnlyList<StockPart>? Parts = null);

/// <summary>
/// The goods of one series (characteristic) and one state within a holding. A null <see cref="CharacteristicId"/> is goods without a
/// series; a null <see cref="StateId"/> is New.
/// </summary>
public sealed record StockPart(
    Guid? CharacteristicId,
    string? Characteristic,
    Guid? StateId,
    string State,
    bool CanBeSold,
    decimal Quantity);

/// <summary>A part of one warehouse's holding of one product that is of a series or not New.</summary>
public sealed record StockAsOfPart(Guid WarehouseId, Guid ProductId, StockPart Part);

/// <summary>
/// How a holding splits by series and state. Only the parts that are of a series or not New are kept apart: the rest of the holding
/// is New goods without a series.
/// </summary>
public static class StockSplit
{
    /// <summary>The name of the built-in state, which may be sold.</summary>
    public const string New = "New";

    /// <summary>
    /// The whole of a holding of <paramref name="total"/>: what is left after <paramref name="apart"/> as New goods without a series,
    /// then <paramref name="apart"/> added up by series and state.
    /// </summary>
    public static IReadOnlyList<StockPart> Of(decimal total, IEnumerable<StockPart> apart)
    {
        var parts = apart
            .GroupBy(part => (part.CharacteristicId, part.StateId))
            .Select(group => group.First() with { Quantity = group.Sum(part => part.Quantity) })
            .Where(part => part.Quantity != 0m)
            .OrderBy(part => part.CharacteristicId is null ? 0 : 1)
            .ThenBy(part => part.Characteristic, StringComparer.OrdinalIgnoreCase)
            .ThenBy(part => part.StateId is null ? 0 : 1)
            .ThenBy(part => part.State, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var rest = total - parts.Sum(part => part.Quantity);
        if (rest != 0m)
        {
            parts.Insert(0, new StockPart(null, null, null, New, CanBeSold: true, rest));
        }

        return parts;
    }

    /// <summary>What of a holding is in states that may be sold. Reservations are not taken off.</summary>
    public static decimal Sellable(decimal total, IEnumerable<StockPart> apart) =>
        total - apart.Where(part => !part.CanBeSold).Sum(part => part.Quantity);
}

/// <summary><see cref="Mismatched"/> counts the products in a warehouse whose parts do not add up to the balance.</summary>
public sealed record StockPartsCheck(int Mismatched)
{
    public bool Matches => Mismatched == 0;
}

/// <summary>One warehouse's holding of one product at a date; without a warehouse, what all of them hold together.</summary>
public sealed record StockAsOfRow(Guid? WarehouseId, Guid ProductId, decimal Quantity, Money Value);

/// <summary>A movement the ledger's stock rule posts, with the signed cost it posts, so the reconciliation can subtract a pending one.</summary>
public sealed record PostableMovement(Guid Id, decimal TotalCost);

/// <summary>A count adjustment with a cost: its signed cost and the moment it was recorded.</summary>
public sealed record CountMovement(Guid Id, decimal TotalCost, DateTimeOffset OccurredAt);
