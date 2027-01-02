using ErpCore.Modules.Catalog.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Domain;

/// <summary>One line of the invoice whose order part is asked for, with its VAT and its gross as the invoice counts them.</summary>
internal sealed record BilledLine(SoldPiece Sold, string VatRateCode, VatCategory Category, decimal Gross);

/// <summary>The order's part of one invoice line: what it is worth at no more than the order's prices, and how many pieces it is.</summary>
internal sealed record LinePart(decimal Value, decimal Quantity);

/// <summary>What the posted credit notes took off one invoice line: by returns, their pieces, and by price changes.</summary>
internal sealed record LineCredit(decimal Returned, decimal ReturnedQuantity, decimal Lowered);

/// <summary>
/// How much of an invoice sells what its order still had open, at no more than the order's prices: the most that money taken in advance
/// on the order may pay of it. Goods added to the invoice, and a price raised on it, are paid the ordinary way.
/// </summary>
internal static class OrderPart
{
    /// <param name="lines">The order's lines, in line order.</param>
    /// <param name="posted">The lines of each invoice of the order posted before this one, in the order they were posted.</param>
    /// <param name="invoice">The invoice's lines.</param>
    /// <param name="policy">The VAT policy of the invoice's issue date.</param>
    /// <param name="currency">The currency of the order and the invoice.</param>
    public static Result<decimal> Calculate(
        IReadOnlyList<OrderedPiece> lines,
        IEnumerable<IReadOnlyList<SoldPiece>> posted,
        IReadOnlyList<BilledLine> invoice,
        VatPolicy policy,
        Currency currency)
    {
        var parts = ByLine(lines, posted, invoice, policy, currency);

        // Pieces are rounded one by one, so their sum may pass the invoice by a cent.
        return parts.IsSuccess
            ? Result.Success(Math.Min(parts.Value.Values.Sum(part => part.Value), invoice.Sum(line => line.Gross)))
            : Result.Failure<decimal>(parts.Error!);
    }

    /// <summary>The same part for each invoice line that has one, by the line's index in <paramref name="invoice"/>.</summary>
    public static Result<IReadOnlyDictionary<int, LinePart>> ByLine(
        IReadOnlyList<OrderedPiece> lines,
        IEnumerable<IReadOnlyList<SoldPiece>> posted,
        IReadOnlyList<BilledLine> invoice,
        VatPolicy policy,
        Currency currency)
    {
        var parts = new Dictionary<int, LinePart>();
        foreach (var pieces in OrderMatching.Match(lines, posted, [.. invoice.Select(line => line.Sold)]).GroupBy(piece => piece.Index))
        {
            var line = invoice[pieces.Key];
            var quantity = pieces.Sum(piece => piece.Quantity);

            // A line wholly from the order at no more than its price counts as the invoice states it, so no cent of rounding is left over.
            if (quantity == line.Sold.Quantity
                && pieces.All(piece => Price(line.Sold.UnitPrice, line.Sold.DiscountPercent) <= Price(piece.Line.UnitPrice, piece.Line.DiscountPercent)))
            {
                parts[pieces.Key] = new LinePart(line.Gross, quantity);
                continue;
            }

            var part = 0m;
            foreach (var piece in pieces)
            {
                var sold = Gross(piece.Quantity, line.Sold.UnitPrice, line.Sold.DiscountPercent, line, policy, currency);
                var ordered = Gross(piece.Quantity, piece.Line.UnitPrice, piece.Line.DiscountPercent, line, policy, currency);

                // An order saved before the limit may be worth more than the books hold; the invoice, which fits, is then the lower.
                var beyond = ordered.Error?.Code == VatCalculator.AmountTooLarge;
                if (sold.IsFailure || (ordered.IsFailure && !beyond))
                {
                    return Result.Failure<IReadOnlyDictionary<int, LinePart>>((sold.Error ?? ordered.Error)!);
                }

                part += beyond ? sold.Value : Math.Min(sold.Value, ordered.Value);
            }

            parts[pieces.Key] = new LinePart(Math.Min(part, line.Gross), quantity);
        }

        return Result.Success<IReadOnlyDictionary<int, LinePart>>(parts);
    }

    /// <summary>
    /// What is left of a line's part after its credit notes. A returned piece takes the order's price with it at most, and a price
    /// change counts only where it leaves the line worth less than the part: a raise was never the order's, and neither is its undoing.
    /// </summary>
    public static decimal AfterCredits(LinePart part, decimal gross, LineCredit credit, VatPolicy policy)
    {
        var returned = Math.Min(
            credit.Returned, Math.Round(part.Value * credit.ReturnedQuantity / part.Quantity, policy.Decimals, policy.Midpoint));
        return Math.Max(0m, Math.Min(part.Value - returned, gross - credit.Returned - credit.Lowered));
    }

    private static decimal Price(decimal unitPrice, decimal discountPercent) => unitPrice * (1m - (discountPercent / 100m));

    private static Result<decimal> Gross(decimal quantity, decimal unitPrice, decimal discountPercent, BilledLine line, VatPolicy policy, Currency currency)
    {
        var totals = VatCalculator.Calculate([new LineInput(quantity, unitPrice, discountPercent, line.VatRateCode, line.Category)], policy, currency);
        return totals.IsSuccess ? Result.Success(totals.Value.Gross) : Result.Failure<decimal>(totals.Error!);
    }
}
