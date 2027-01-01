using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Domain;

/// <summary>What a line sells: its product, quantity, unit price and discount, as the document stores them.</summary>
internal sealed record PricedLine(Guid ProductId, decimal Quantity, decimal UnitPrice, decimal DiscountPercent);

/// <summary>
/// The arithmetic of a member's lowest selling price (decisions 82 to 84): a price from a list less the member's largest discount.
/// Nothing is divided to decide, so 90 passes and 89.99 does not when the price is 100 and the limit 10 %.
/// </summary>
internal static class PriceFloor
{
    /// <summary>Beyond what a price or quantity column holds: such a price is never too low, and multiplying it could overflow.</summary>
    public const decimal BeyondStorage = 100_000_000_000_000m;

    /// <summary>
    /// The price or quantity as the column keeps it: 4 decimals, half away from zero. A negative one stays as it came, so that rounding
    /// never turns a value that is refused into one that is accepted.
    /// </summary>
    public static decimal Stored(decimal value) =>
        value is < 0m or >= BeyondStorage ? value : Math.Round(value, 4, MidpointRounding.AwayFromZero);

    /// <summary>The discount as the column keeps it: 2 decimals, half away from zero; one outside 0 to 100 stays as it came.</summary>
    public static decimal StoredDiscount(decimal percent) =>
        percent is < 0m or > 100m ? percent : Math.Round(percent, 2, MidpointRounding.AwayFromZero);

    public static bool Allows(decimal unitPrice, decimal discountPercent, decimal listPrice, decimal maxDiscountPercent) =>
        unitPrice >= BeyondStorage || unitPrice * (100m - discountPercent) >= listPrice * (100m - maxDiscountPercent);

    /// <summary>The lowest price to show, rounded up to 4 decimals: typed without a discount it always passes.</summary>
    public static decimal Lowest(decimal listPrice, decimal maxDiscountPercent) =>
        Math.Ceiling(listPrice * (100m - maxDiscountPercent) * 100m) / 10_000m;

    /// <summary>
    /// Whether a document dated today carries lines saved on an earlier day: it was written ahead, and today's prices were never
    /// asked. False for a document of another day, which has rules of its own. An invoice from before this time was recorded holds
    /// none (the first day of the calendar) and counts as written ahead.
    /// </summary>
    public static bool WrittenAhead(DateOnly documentDate, DateTimeOffset savedAt, DateTimeOffset now, string zone) =>
        documentDate == CompanyTime.Today(now, zone) && CompanyTime.Today(savedAt, zone) < documentDate;

    /// <summary>
    /// Which of <paramref name="lines"/> were already on the document: the same product, price and discount as a stored line, and no
    /// larger a quantity. A stored line answers for one line only; the largest new line is matched first, so no order of lines loses a match.
    /// </summary>
    public static bool[] Kept(IReadOnlyList<PricedLine> lines, IReadOnlyList<PricedLine> stored)
    {
        var kept = new bool[lines.Count];
        var unused = stored.ToList();
        foreach (var (index, line) in lines.Index().OrderByDescending(entry => entry.Item.Quantity))
        {
            var match = unused.FindIndex(old => old.ProductId == line.ProductId
                && old.UnitPrice == line.UnitPrice
                && old.DiscountPercent == line.DiscountPercent
                && old.Quantity >= line.Quantity);
            if (match >= 0)
            {
                kept[index] = true;
                unused.RemoveAt(match);
            }
        }

        return kept;
    }
}
