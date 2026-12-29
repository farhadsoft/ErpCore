using System.Globalization;
using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// A sale and a sales return move their goods on the invoice's date, not on the day it is posted (decision 190). An earlier date is
/// refused when the goods were counted since, when their opening stock is dated later, or when taking them on that date would leave
/// fewer than none at the end of any day from it to today. Nothing already posted changes.
/// </summary>
internal sealed partial class StockPostingService
{
    private const string ShortOnDate = "inventory.short_on_date";

    /// <summary>Only Sales can use this key: the public routes refuse 'sales:'.</summary>
    private static bool IsSales(StockPosting posting) =>
        posting.SourceKey?.StartsWith(MovementSources.SalesKeyPrefix, StringComparison.Ordinal) == true;

    private sealed record DateFault(int Line, string Code, string Message, Dictionary<string, object?> Facts);

    /// <summary>The end of one day on which the stock of some goods changed, or the chosen date itself.</summary>
    private sealed record DayEnd(DateOnly Day, decimal Quantity);

    /// <summary>
    /// Every line that cannot take the invoice's date, at once (decision 174), or nothing. Read under the balance locks, so a posting or
    /// a count of the same goods is either seen here or comes after this one; the check before the money reads it without them, and
    /// posting asks again. Today is always allowed: the lines then meet the ordinary stock rule.
    /// </summary>
    private async Task<Error?> SaleDateRefusalAsync(
        StockPosting posting,
        IReadOnlyList<StockPostingLine> lines,
        DateOnly issued,
        DateOnly today,
        string timeZone,
        Dictionary<(Guid Warehouse, Guid Product), StockBalance> balances,
        LockedParts parts,
        bool allowNegative,
        CancellationToken cancellationToken)
    {
        if (issued >= today)
        {
            return null;
        }

        var covered = (await CoveredLinesAsync(issued, posting, timeZone, cancellationToken)).ToDictionary(line => line.Line);
        var shorts = posting.Kind == StockMovementKinds.Issue
            ? await ShortSinceAsync(
                posting.WarehouseId, lines, covered.Keys.ToHashSet(), issued, balances, parts, allowNegative, cancellationToken)
            : [];
        if (covered.Count == 0 && shorts.Count == 0)
        {
            return null;
        }

        var faulted = covered.Keys.Concat(shorts.Keys).Order().ToList();
        var values = await characteristics.GetAsync(
            [.. faulted.Where(index => lines[index].CharacteristicId is not null).Select(index => lines[index].CharacteristicId!.Value)],
            cancellationToken);
        var isReturn = posting.Kind == StockMovementKinds.Receipt;
        var date = Day(issued);

        // A goods receipt dated before the company's records start is refused, so it is not advised for such a date.
        var receiptByDate = shorts.Count == 0
            || await moneyStart.CompanyStartAsync(cancellationToken) is not { } start
            || issued >= start;

        // Short goods of an added state are named with it; so are New ones where the product also has stock in another state.
        var stateNames = shorts.Keys.Any(index => lines[index].StateId is not null)
            ? await db.States.AsNoTracking().ToDictionaryAsync(entry => entry.Id.Value, entry => entry.Name, cancellationToken)
            : [];
        var faults = new List<DateFault>();
        foreach (var index in faulted)
        {
            var line = lines[index];
            var product = await products.GetAsync(line.ProductId, cancellationToken);
            var value = line.CharacteristicId is { } named ? values.GetValueOrDefault(named)?.Value : null;
            var label = (product is null ? "this product" : $"{product.Code} {product.Name}") + (value is null ? string.Empty : $", {value}");
            var facts = new Dictionary<string, object?>
            {
                ["productCode"] = product?.Code,
                ["productName"] = product?.Name,
                ["characteristic"] = value,
                ["issueDate"] = date,
                ["creditNote"] = isReturn,
            };

            string code;
            string message;
            if (covered.TryGetValue(index, out var since))
            {
                var day = Day(since.Day);
                if (since.Counted)
                {
                    code = "inventory.sold_before_count";
                    facts["countedOn"] = day;

                    // After a count of today "later than the count" would read as a day to come, so today is named alone.
                    var countedToday = since.Day == today;
                    facts["countedToday"] = countedToday;
                    var later = countedToday ? "today" : "later than the count (today is always allowed)";
                    message = isReturn
                        ? $"{label} was counted on {day}, so a credit note of {date} cannot return it. Create a new credit note dated {later} and mark this one for deletion."
                        : $"{label} was counted on {day}, so it cannot leave stock on {date}. "
                            + (countedToday ? "Date the invoice today." : "Date the invoice later than the count; today is always allowed.");
                }
                else
                {
                    code = "inventory.sold_before_opening";
                    facts["openedOn"] = day;
                    message = isReturn
                        ? $"{label} has opening stock from {day}, so a credit note of {date} cannot return it. Create a new credit note dated {day} or later and mark this one for deletion."
                        : $"{label} has opening stock from {day}, so it cannot leave stock on {date}. Date the invoice {day} or later.";
                }
            }
            else
            {
                var (low, requested, enoughFrom) = shorts[index];
                code = ShortOnDate;
                var elsewhere = parts.Holdings(balances[(posting.WarehouseId, line.ProductId)], line.CharacteristicId)
                    .Any(holding => holding.State is not null && holding.Quantity != 0);
                var state = line.StateId is { } added
                    ? stateNames.GetValueOrDefault(added, "?")
                    : elsewhere ? StockState.BuiltInNewName : null;
                facts["state"] = state;
                facts["newState"] = line.StateId is null && elsewhere;
                facts["receiptByDate"] = receiptByDate;
                facts["available"] = Quantity(low.Quantity);
                facts["requested"] = Quantity(requested);
                facts["missing"] = Quantity(requested - low.Quantity);
                facts["onDate"] = Day(low.Day);
                facts["enoughFrom"] = enoughFrom is { } holds ? Day(holds) : null;
                var advice = (enoughFrom, low.Quantity > 0) switch
                {
                    ({ } day, true) => $"Date the invoice {Day(day)} or later, or lower the quantity to {Quantity(low.Quantity)}.",
                    ({ } day, false) => $"Date the invoice {Day(day)} or later, or remove the line.",
                    (null, true) when receiptByDate => $"Lower the quantity to {Quantity(low.Quantity)}, or first enter the missing goods with a receipt dated {date} or earlier.",
                    (null, false) when receiptByDate => $"First enter the goods with a receipt dated {date} or earlier, or remove the line.",
                    (null, true) => $"Lower the quantity to {Quantity(low.Quantity)}, or first enter the missing goods with a receipt and date the invoice on its date or later.",
                    (null, false) => "First enter the goods with a receipt and date the invoice on its date or later, or remove the line.",
                };
                var inState = state is null ? string.Empty : $" in state {state}";
                message = $"{label}{inState}: on {Day(low.Day)} only {Quantity(low.Quantity)} in stock, {Quantity(requested)} needed, {Quantity(requested - low.Quantity)} missing. {advice}";
            }

            faults.Add(new DateFault(index, code, message, facts));
        }

        var first = faults[0];
        var extensions = new Dictionary<string, object?>(first.Facts);
        if (faults.Count > 1)
        {
            extensions["dateFaults"] = faults
                .Select(fault => new Dictionary<string, object?>(fault.Facts) { ["code"] = fault.Code, ["line"] = fault.Line })
                .ToList();
        }

        return new Error(
            first.Code,
            first.Message,
            faults.ToDictionary(
                fault => $"/lines/{fault.Line}/{(fault.Code == ShortOnDate ? "quantity" : "productId")}",
                fault => (IReadOnlyList<string>)[fault.Message]),
            extensions);

        static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The lines of a sale that would leave fewer than none at the end of some day from <paramref name="issued"/> to today: the lowest
    /// stock since then (less what earlier lines of this invoice take), the line's quantity, and the first date from which it holds, if
    /// any. The past is what is there now less what later days moved, which is how the stock report of a past date counts it.
    /// </summary>
    private async Task<Dictionary<int, (DayEnd Low, decimal Requested, DateOnly? EnoughFrom)>> ShortSinceAsync(
        Guid warehouseId,
        IReadOnlyList<StockPostingLine> lines,
        HashSet<int> skip,
        DateOnly issued,
        Dictionary<(Guid Warehouse, Guid Product), StockBalance> balances,
        LockedParts parts,
        bool allowNegative,
        CancellationToken cancellationToken)
    {
        var warehouse = new WarehouseId(warehouseId);
        var productIds = lines.Select(line => line.ProductId).Distinct().ToList();

        // A movement recorded before its date was stored belongs to the UTC day of its instant, as in the stock report.
        var cutoff = new DateTimeOffset(issued.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var movements = db.Movements.AsNoTracking()
            .Where(movement => movement.WarehouseId == warehouse && productIds.Contains(movement.ProductId));

        // Summed by the database, a row for each goods and day: the balances are locked while this is read.
        var dated = await movements
            .Where(movement => movement.MovementDate > issued)
            .GroupBy(movement => new { movement.ProductId, movement.CharacteristicId, movement.StateId, movement.MovementDate })
            .Select(day => new
            {
                day.Key.ProductId,
                day.Key.CharacteristicId,
                day.Key.StateId,
                day.Key.MovementDate,
                Quantity = day.Sum(movement => movement.Quantity),
            })
            .ToListAsync(cancellationToken);
        var undated = await movements
            .Where(movement => movement.MovementDate == null && movement.OccurredAt >= cutoff)
            .Select(movement => new { movement.ProductId, movement.CharacteristicId, movement.StateId, movement.OccurredAt, movement.Quantity })
            .ToListAsync(cancellationToken);
        var changes = dated
            .Select(row => (row.ProductId, row.CharacteristicId, State: row.StateId?.Value, Day: row.MovementDate!.Value, row.Quantity))
            .Concat(undated.Select(row => (row.ProductId, row.CharacteristicId, State: row.StateId?.Value,
                Day: CompanyTime.Today(row.OccurredAt, CompanyTime.Utc), row.Quantity)))
            .GroupBy(movement => (movement.ProductId, movement.CharacteristicId, movement.State))
            .ToDictionary(
                goods => goods.Key,
                goods => goods
                    .GroupBy(movement => movement.Day)
                    .OrderBy(day => day.Key)
                    .Select(day => new DayEnd(day.Key, day.Sum(movement => movement.Quantity)))
                    .ToList());

        var taken = new Dictionary<(Guid, Guid?, Guid?), decimal>();
        var shorts = new Dictionary<int, (DayEnd, decimal, DateOnly?)>();
        foreach (var (index, line) in lines.Index())
        {
            if (skip.Contains(index))
            {
                continue;
            }

            var goods = (line.ProductId, line.CharacteristicId, line.StateId);
            var before = taken.GetValueOrDefault(goods);
            var moved = changes.GetValueOrDefault(goods) ?? [];
            var quantity = parts.Available(balances[(warehouseId, line.ProductId)], line.CharacteristicId, line.StateId)
                - moved.Sum(day => day.Quantity) - before;
            var days = new List<DayEnd> { new(issued, quantity) };
            foreach (var day in moved)
            {
                quantity += day.Quantity;
                days.Add(new DayEnd(day.Day, quantity));
            }

            bool Lacks(DayEnd day) => IsShort(day.Quantity, line.Quantity, allowNegative, line.StateId);
            var low = days.MinBy(day => day.Quantity)!;
            if (!Lacks(low))
            {
                taken[goods] = before + line.Quantity;
                continue;
            }

            var last = days.FindLastIndex(Lacks);
            shorts[index] = (low, line.Quantity, last + 1 < days.Count ? days[last + 1].Day : null);
        }

        return shorts;
    }
}
