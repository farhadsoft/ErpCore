namespace ErpCore.Modules.Sales.Domain;

/// <summary>One posted invoice of an order: what was paid on it, and what of it is the order's after its credit notes.</summary>
internal sealed record PaidInvoice(decimal Paid, decimal OrderPart);

/// <summary>
/// What is paid, moved and sold of an order (plan 60, H5). Derived from its documents on every read and never stored. Each state is
/// <c>none</c>, <c>part</c> or <c>full</c>.
/// </summary>
internal static class OrderStates
{
    public const string None = "none";
    public const string Part = "part";
    public const string Full = "full";

    /// <param name="lines">The order's lines.</param>
    /// <param name="open">What no posted invoice holds yet, by line id.</param>
    public static string Sold(IReadOnlyList<OrderedPiece> lines, IReadOnlyDictionary<Guid, decimal> open)
    {
        if (lines.All(line => open[line.LineId] == line.Quantity))
        {
            return None;
        }

        return lines.All(line => open[line.LineId] == 0m) ? Full : Part;
    }

    /// <summary>
    /// Moved is what the shop has taken in; full is when something was and nothing is left to send or on the way. Null where the
    /// question does not arise: an order without goods, and one sold in full that nothing was ever sent for.
    /// </summary>
    /// <param name="goods">The order's goods, by product and characteristic.</param>
    /// <param name="soldInFull">Every line is on a posted invoice.</param>
    /// <param name="sent">The order has a transfer.</param>
    public static string? Moved(IReadOnlyList<ToSend> goods, bool soldInFull, bool sent)
    {
        if (goods.Count == 0 || (soldInFull && !sent))
        {
            return null;
        }

        if (goods.All(row => row.Moved == 0m))
        {
            return None;
        }

        return goods.All(row => row.Left == 0m && row.InTransit == 0m) ? Full : Part;
    }

    /// <summary>
    /// The money held on the order, and what was paid on each of its posted invoices but no more than the order's part of it: extra
    /// goods on an invoice do not count as the order's payment, and a credit note lowers it.
    /// </summary>
    public static decimal PaidAmount(decimal held, IEnumerable<PaidInvoice> invoices) =>
        held + invoices.Sum(invoice => Math.Max(0m, Math.Min(invoice.Paid, invoice.OrderPart)));

    /// <param name="paid">What <see cref="PaidAmount"/> answered.</param>
    /// <param name="total">What the order comes to at its own prices.</param>
    /// <param name="settled">Nothing is left to sell and nothing is owed: full, whatever cents or lower prices make the sum.</param>
    public static string Paid(decimal paid, decimal total, bool settled)
    {
        if (settled || (paid > 0m && paid >= total))
        {
            return Full;
        }

        return paid > 0m ? Part : None;
    }
}
