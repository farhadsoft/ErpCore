namespace ErpCore.Modules.Sales.Domain;

/// <summary>One order line, as far as matching invoices to it is concerned.</summary>
internal sealed record OrderedPiece(
    Guid LineId,
    Guid ProductId,
    decimal Quantity,
    decimal UnitPrice,
    decimal DiscountPercent,
    Guid? CharacteristicId = null);

/// <summary>One invoice line, as far as matching it to an order is concerned.</summary>
internal sealed record SoldPiece(
    Guid ProductId,
    decimal Quantity,
    decimal UnitPrice,
    decimal DiscountPercent,
    Guid? CharacteristicId = null);

/// <summary>A quantity of one invoice line, by its index in the invoice, that sells one order line.</summary>
internal sealed record MatchedPiece(int Index, OrderedPiece Line, decimal Quantity);

/// <summary>
/// Which order lines the order's invoices sell. No sold quantity is stored: it is worked out from the order's live invoices
/// (those not marked for deletion), so an edited, marked or unmarked invoice changes the answer by itself.
/// </summary>
internal static class OrderMatching
{
    /// <summary>
    /// The open quantity of each order line after <paramref name="invoices"/>, taken in the order given. Within one invoice a piece
    /// first fills order lines of its product with its own price and discount, those of its characteristic before the others; what
    /// is left of it then fills the other lines of its product, those of its characteristic first. The price comes before the
    /// characteristic: the price check counts the room left at a price, and another value sold at that price must use it up. The
    /// first order line is filled first. A line never goes below zero: what an invoice holds beyond the order counts for nothing.
    /// </summary>
    /// <param name="lines">The order's lines, in line order.</param>
    /// <param name="invoices">The lines of each invoice made from the order.</param>
    public static Dictionary<Guid, decimal> Open(IReadOnlyList<OrderedPiece> lines, IEnumerable<IReadOnlyList<SoldPiece>> invoices)
    {
        var open = lines.ToDictionary(line => line.LineId, line => line.Quantity);
        foreach (var invoice in invoices)
        {
            _ = Fill(lines, open, invoice);
        }

        return open;
    }

    /// <summary>What <paramref name="invoice"/> sells of the order after <paramref name="earlier"/> took theirs, by the same rule.</summary>
    public static IReadOnlyList<MatchedPiece> Match(
        IReadOnlyList<OrderedPiece> lines,
        IEnumerable<IReadOnlyList<SoldPiece>> earlier,
        IReadOnlyList<SoldPiece> invoice) =>
        Fill(lines, Open(lines, earlier), invoice);

    private static List<MatchedPiece> Fill(IReadOnlyList<OrderedPiece> lines, Dictionary<Guid, decimal> open, IReadOnlyList<SoldPiece> invoice)
    {
        var matched = new List<MatchedPiece>();
        var left = invoice.Select(piece => piece.Quantity).ToArray();
        foreach (var (sameValueOnly, samePriceOnly) in ((bool, bool)[])[(true, true), (false, true), (true, false), (false, false)])
        {
            for (var index = 0; index < invoice.Count; index++)
            {
                var piece = invoice[index];
                foreach (var line in lines)
                {
                    if (line.ProductId != piece.ProductId
                        || (sameValueOnly && line.CharacteristicId != piece.CharacteristicId)
                        || (samePriceOnly && (line.UnitPrice != piece.UnitPrice || line.DiscountPercent != piece.DiscountPercent)))
                    {
                        continue;
                    }

                    var taken = Math.Min(left[index], open[line.LineId]);
                    if (taken <= 0m)
                    {
                        continue;
                    }

                    open[line.LineId] -= taken;
                    left[index] -= taken;
                    matched.Add(new MatchedPiece(index, line, taken));
                }
            }
        }

        return matched;
    }
}
