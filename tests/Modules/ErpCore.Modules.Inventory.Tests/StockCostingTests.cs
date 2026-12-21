using ErpCore.Modules.Inventory.Domain;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace ErpCore.Modules.Inventory.Tests;

internal enum MovementKind
{
    Receipt,
    Issue,
}

/// <summary>One generated movement. An issue may exceed the stock; the property caps it, which keeps every sequence non-negative.</summary>
internal sealed record Movement(MovementKind Kind, decimal Quantity, decimal UnitCost);

internal sealed record Movements(IReadOnlyList<Movement> Items);

internal static class StockGenerators
{
    private static Gen<decimal> Quantity() =>
        from units in Gen.Choose(1, 9)
        from fraction in Gen.Choose(0, 999)
        select units + (fraction / 1000m);

    private static Gen<decimal> UnitCost() =>
        from cents in Gen.Choose(0, 3_000_000)
        select cents / 10_000m;

    private static Gen<Movement> Movement() =>
        from receipt in Gen.Elements(true, false)
        from quantity in Quantity()
        from unitCost in UnitCost()
        select new Movement(receipt ? MovementKind.Receipt : MovementKind.Issue, quantity, unitCost);

    internal static Arbitrary<Movements> Sequences() =>
        (from count in Gen.Choose(1, 12)
         from movements in Gen.ListOf(Movement(), count)
         select new Movements(movements)).ToArbitrary();
}

/// <summary>
/// The moving weighted average, as the one place it is computed: a receipt keeps its own cost, an issue takes the average, and emptying
/// the balance leaves no rounding residue.
/// </summary>
public sealed class StockCostingTests
{
    [Fact]
    public void Two_receipts_average_and_an_issue_takes_the_average()
    {
        var balance = StockBalanceState.Empty;

        (balance, _) = StockCosting.Receive(balance, 10m, 10.00m);
        (balance, _) = StockCosting.Receive(balance, 10m, 13.00m);
        Assert.Equal(11.5000m, balance.AverageUnitCost);

        var (after, cost) = StockCosting.Issue(balance, 5m);
        Assert.Equal(57.50m, cost);
        Assert.Equal(15m, after.Quantity);
        Assert.Equal(172.50m, after.TotalCost);
    }

    [Fact]
    public void Emptying_the_balance_takes_its_whole_cost_so_nothing_rounds_away()
    {
        var balance = StockBalanceState.Empty;
        (balance, _) = StockCosting.Receive(balance, 3m, 3.3333m);

        var (after, cost) = StockCosting.Issue(balance, 3m);

        Assert.Equal(balance.TotalCost, cost);
        Assert.Equal(0m, after.Quantity);
        Assert.Equal(0m, after.TotalCost);
    }

    [Fact]
    public void Emptying_a_large_balance_does_not_leak_the_average_rounding()
    {
        // 1.00 over 201 units is 0.004975..., stored as 0.0050: 201 x 0.0050 is 1.005, which rounds to 1.01. Only taking the whole
        // remaining cost keeps the emptied balance at zero.
        var (after, cost) = StockCosting.Issue(new StockBalanceState(201m, 1.00m, 0.005m), 201m);

        Assert.Equal(1.00m, cost);
        Assert.Equal(0m, after.TotalCost);
    }

    [Fact]
    public void A_receipt_into_an_empty_balance_records_the_unit_cost_as_the_last_one()
    {
        var (balance, cost) = StockCosting.Receive(StockBalanceState.Empty, 4m, 2.5m);

        Assert.Equal(10.00m, cost);
        Assert.Equal(2.5m, balance.LastUnitCost);
        Assert.Equal(2.5m, balance.AverageUnitCost);
    }

    [Property(Arbitrary = [typeof(StockGenerators)])]
    internal bool The_balance_total_is_the_sum_of_its_movement_costs_and_zero_when_empty(Movements input)
    {
        var balance = StockBalanceState.Empty;
        var sum = 0m;

        foreach (var movement in input.Items)
        {
            if (movement.Kind == MovementKind.Receipt)
            {
                (balance, var cost) = StockCosting.Receive(balance, movement.Quantity, movement.UnitCost);
                sum += cost;
                continue;
            }

            // The sequence never goes negative: an issue larger than the stock issues what is there.
            var quantity = Math.Min(movement.Quantity, balance.Quantity);
            if (quantity <= 0)
            {
                continue;
            }

            (balance, var issued) = StockCosting.Issue(balance, quantity);
            sum -= issued;
        }

        return balance.TotalCost == sum && (balance.Quantity != 0 || balance.TotalCost == 0);
    }
}
