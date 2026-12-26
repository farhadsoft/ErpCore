namespace ErpCore.Modules.Sales.Domain;

/// <summary>What one transfer of an order has done with one product and characteristic.</summary>
internal sealed record SentPiece(Guid ProductId, Guid? CharacteristicId, decimal TakenIn, decimal OnTheWay);

/// <summary>One product and characteristic of an order, as far as sending it to the shop is concerned.</summary>
/// <param name="CharacteristicId">Null also when what was sent cannot be told apart by characteristic.</param>
/// <param name="Quantity">What was ordered.</param>
/// <param name="Moved">What the shop has taken in from the order's transfers.</param>
/// <param name="InTransit">What is on the way.</param>
/// <param name="Left">What may still be sent.</param>
internal sealed record ToSend(
    Guid ProductId,
    Guid? CharacteristicId,
    decimal Quantity,
    decimal Moved,
    decimal InTransit,
    decimal Left);

/// <summary>
/// How much of an order may still be sent to its shop (plan 60, H1). Per product and characteristic:
/// ordered - max(taken in, sold on posted invoices) - on the way, and never below zero. Goods sold from the shop's own stock need no
/// transfer, and goods that were sent and then sold are the same goods, so the two are not added. What was written off or confirmed
/// back at the source is in neither, so it may be sent again.
///
/// A characteristic is told apart while every transfer and the request can be: a transfer posted while characteristics were switched
/// off carries none, and then the product is counted as one.
/// </summary>
internal static class TransferCap
{
    /// <param name="lines">The order's lines, in line order.</param>
    /// <param name="postedInvoices">The lines of each posted invoice made from the order, the earliest first.</param>
    /// <param name="sent">What the order's transfers have done.</param>
    /// <param name="asOne">Products to count as one whatever their characteristics.</param>
    public static IReadOnlyList<ToSend> Of(
        IReadOnlyList<OrderedPiece> lines,
        IEnumerable<IReadOnlyList<SoldPiece>> postedInvoices,
        IReadOnlyList<SentPiece> sent,
        IReadOnlySet<Guid>? asOne = null)
    {
        var open = OrderMatching.Open(lines, postedInvoices);
        var rows = new List<ToSend>();
        foreach (var product in lines.GroupBy(line => line.ProductId))
        {
            var mine = sent.Where(piece => piece.ProductId == product.Key).ToList();
            var named = product.Select(line => line.CharacteristicId).ToHashSet();
            var whole = asOne?.Contains(product.Key) == true
                || (!named.Contains(null) && mine.Any(piece => !named.Contains(piece.CharacteristicId)));
            foreach (var key in product.GroupBy(line => whole ? null : line.CharacteristicId))
            {
                // A piece no line names goes to the lines that name none, which any characteristic serves.
                var here = mine
                    .Where(piece => whole
                        || piece.CharacteristicId == key.Key
                        || (key.Key is null && !named.Contains(piece.CharacteristicId)))
                    .ToList();
                var ordered = key.Sum(line => line.Quantity);
                var sold = ordered - key.Sum(line => open[line.LineId]);
                var moved = here.Sum(piece => piece.TakenIn);
                var inTransit = here.Sum(piece => piece.OnTheWay);
                rows.Add(new ToSend(
                    product.Key,
                    key.Key,
                    ordered,
                    moved,
                    inTransit,
                    Math.Max(0m, ordered - Math.Max(moved, sold) - inTransit)));
            }
        }

        return rows;
    }
}
