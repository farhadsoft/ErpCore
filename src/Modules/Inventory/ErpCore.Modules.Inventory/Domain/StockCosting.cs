namespace ErpCore.Modules.Inventory.Domain;

/// <summary>What one warehouse holds of one product: the quantity, the total cost still in stock and the last unit cost paid,
/// which is never negative.</summary>
internal readonly record struct StockBalanceState(decimal Quantity, decimal TotalCost, decimal LastUnitCost)
{
    public static StockBalanceState Empty => new(0m, 0m, 0m);

    /// <summary>The moving weighted average: the total cost over the quantity, or the last unit cost when nothing is left.</summary>
    public decimal AverageUnitCost =>
        Quantity > 0 ? StockCosting.Round(TotalCost / Quantity, 4) : LastUnitCost;
}

/// <summary>
/// The moving weighted average cost of one balance, in one place. A receipt adds its own cost; an issue takes the average of what is
/// there, and when it empties the balance it takes the whole remaining cost, so no rounding residue stays behind. A transfer is an issue
/// from one warehouse and a receipt into the other at exactly that cost. The rounding is the plan's: four decimals for a unit cost, two
/// for a total, always away from zero.
/// </summary>
internal static class StockCosting
{
    public const int UnitDecimals = 4;

    public const int TotalDecimals = 2;

    public static decimal Round(decimal value, int decimals) =>
        Math.Round(value, decimals, MidpointRounding.AwayFromZero);

    /// <summary>Stock coming in at a unit cost: the cost of the movement and the balance after it.</summary>
    public static (StockBalanceState Balance, decimal Cost) Receive(
        StockBalanceState balance,
        decimal quantity,
        decimal unitCost)
    {
        var cost = Round(quantity * unitCost, TotalDecimals);
        return (
            balance with
            {
                Quantity = balance.Quantity + quantity,
                TotalCost = balance.TotalCost + cost,
                // A negative cost (a return or a count surplus below a negative average) is no price paid: it never becomes one.
                LastUnitCost = unitCost < 0 ? balance.LastUnitCost : unitCost,
            },
            cost);
    }

    /// <summary>Stock coming in at a known total cost, as the second half of a transfer: the cost is not recomputed.</summary>
    public static StockBalanceState ReceiveAtCost(StockBalanceState balance, decimal quantity, decimal cost) =>
        balance with
        {
            Quantity = balance.Quantity + quantity,
            TotalCost = balance.TotalCost + cost,
            LastUnitCost = quantity > 0 && cost >= 0 ? Round(cost / quantity, UnitDecimals) : balance.LastUnitCost,
        };

    /// <summary>
    /// The part of a sent line's cost that belongs to the first <paramref name="closed"/> units of it. One action takes the difference
    /// of this before and after it, so the parts of a line add up exactly to its cost once all of it is closed, and none has the
    /// opposite sign of the cost, whatever the order of the actions.
    /// </summary>
    public static decimal ClosedCost(decimal sentCost, decimal sentQuantity, decimal closed)
    {
        if (closed == sentQuantity)
        {
            return sentCost;
        }

        // Multiplied first, so a tie in the third decimal stays a tie; divided first only where the product would not fit.
        var cost = closed == 0m || Math.Abs(sentCost) <= decimal.MaxValue / closed
            ? sentCost * closed / sentQuantity
            : sentCost * (closed / sentQuantity);
        return Round(cost, TotalDecimals);
    }

    /// <summary>
    /// What a count's differences of one balance are worth, one product holding a line for each of its values. The balance has one
    /// average cost, so goods that only changed their value are worth nothing and only the sum of the differences is: it is priced
    /// at the unit cost held before any line moved, and a sum that empties the balance takes its whole remaining cost, as an issue
    /// does. All of it goes on one line, the largest difference on the side of the sum (the first of equals), because the ledger
    /// books each movement that has a value by itself: a value spread over the lines would be a loss and a gain nobody made. A
    /// surplus sets the last unit cost only when more was found than was missing. For one difference this is Receive or Issue.
    /// </summary>
    public static (decimal UnitCost, decimal LastUnitCost, decimal[] Costs) Adjust(
        StockBalanceState balance,
        IReadOnlyList<decimal> quantities)
    {
        var unitCost = balance.AverageUnitCost;
        var counted = quantities.Sum();
        var carrier = 0;
        for (var index = 1; index < quantities.Count; index++)
        {
            if (counted > 0 ? quantities[index] > quantities[carrier] : quantities[index] < quantities[carrier])
            {
                carrier = index;
            }
        }

        var costs = new decimal[quantities.Count];
        costs[carrier] = counted < 0 && balance.Quantity + counted == 0
            ? -balance.TotalCost
            : Round(counted * unitCost, TotalDecimals);

        return (unitCost, counted > 0 && unitCost >= 0 ? unitCost : balance.LastUnitCost, costs);
    }

    /// <summary>Stock going out at the moving average; emptying the balance takes its whole remaining cost.</summary>
    public static (StockBalanceState Balance, decimal Cost) Issue(StockBalanceState balance, decimal quantity)
    {
        var cost = balance.Quantity - quantity == 0
            ? balance.TotalCost
            : Round(balance.AverageUnitCost * quantity, TotalDecimals);
        return (
            balance with
            {
                Quantity = balance.Quantity - quantity,
                TotalCost = balance.TotalCost - cost,
            },
            cost);
    }

    /// <summary>
    /// Takes a cancelled receipt's own cost out of a balance, once per product (plan "cancel a wrong goods receipt", section 4).
    /// <paramref name="quantity"/> and <paramref name="receiptCost"/> are the sums the receipt's own movements stored, never recomputed.
    /// If the quantity left after it is zero the whole value goes; otherwise the value that goes is the receipt's cost, capped at what
    /// the balance holds. The part of the cost that is no longer in stock is <c>receiptCost - Value</c> (it goes to cost of goods).
    /// </summary>
    public static (StockBalanceState Balance, decimal Value, decimal UnitCost) CancelReceipt(
        StockBalanceState balance,
        decimal quantity,
        decimal receiptCost)
    {
        var left = balance.Quantity - quantity;
        var value = left == 0m ? balance.TotalCost : Math.Min(receiptCost, balance.TotalCost);
        return (
            balance with { Quantity = left, TotalCost = balance.TotalCost - value },
            value,
            quantity == 0m ? 0m : Round(value / quantity, UnitDecimals));
    }
}
