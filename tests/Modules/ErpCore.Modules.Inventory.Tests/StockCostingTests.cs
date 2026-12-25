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

    [Fact]
    public void A_negative_cost_coming_in_never_becomes_the_last_unit_cost()
    {
        // A sales return or a count surplus below a negative average (GH #935).
        var (balance, cost) = StockCosting.Receive(new StockBalanceState(1m, -170.00m, 10.00m), 1m, -170m);

        Assert.Equal(-170.00m, cost);
        Assert.Equal(-340.00m, balance.TotalCost);
        Assert.Equal(10.00m, balance.LastUnitCost);
    }

    [Theory]
    [InlineData("1", "-170.00")]
    [InlineData("1000", "-0.01")]
    public void A_transfer_of_a_negative_cost_keeps_the_last_unit_cost(string quantity, string cost)
    {
        var balance = StockCosting.ReceiveAtCost(
            new StockBalanceState(0m, 0m, 7.00m),
            decimal.Parse(quantity, System.Globalization.CultureInfo.InvariantCulture),
            decimal.Parse(cost, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(7.00m, balance.LastUnitCost);
    }

    [Fact]
    public void Rounding_alone_can_leave_a_negative_value_on_a_positive_quantity()
    {
        // Negative stock is not needed: 0.15 over 1000 units averages 0.00015, stored as 0.0002, and 999 units take 0.20.
        var (balance, _) = StockCosting.Receive(StockBalanceState.Empty, 1m, 0.15m);
        (balance, _) = StockCosting.Receive(balance, 999m, 0m);

        var (after, _) = StockCosting.Issue(balance, 999m);

        Assert.Equal((1m, -0.05m), (after.Quantity, after.TotalCost));
    }

    [Theory]
    [InlineData(5, 15)]
    [InlineData(-5, 15)]
    [InlineData(-15, 15)]
    [InlineData(-5, -2)]
    public void A_count_with_one_difference_is_valued_as_a_receipt_or_an_issue(int difference, int held)
    {
        var balance = new StockBalanceState(held, 40.00m, 3.00m);
        var (_, cost) = difference > 0
            ? StockCosting.Receive(balance, difference, balance.AverageUnitCost)
            : StockCosting.Issue(balance, -difference);

        var adjusted = StockCosting.Adjust(balance, [difference]);

        Assert.Equal(difference > 0 ? cost : -cost, Assert.Single(adjusted.Costs));
        Assert.Equal(balance.AverageUnitCost, adjusted.UnitCost);
    }

    [Theory]
    [InlineData(-20, 20)]
    [InlineData(20, -20)]
    public void Goods_that_only_change_their_value_change_neither_the_worth_nor_the_last_price(int first, int second)
    {
        var balance = new StockBalanceState(20m, 40.00m, 3.00m);

        var adjusted = StockCosting.Adjust(balance, [first, second]);

        Assert.Equal([0m, 0m], adjusted.Costs);
        Assert.Equal(3.00m, adjusted.LastUnitCost);
    }

    [Fact]
    public void Count_lines_add_up_to_the_value_of_their_whole_difference()
    {
        var balance = new StockBalanceState(3m, 10.00m, 4.00m);

        var adjusted = StockCosting.Adjust(balance, [-1m, -1m, 4m]);

        Assert.Equal([0m, 0m, 6.67m], adjusted.Costs);
        Assert.Equal(3.3333m, adjusted.LastUnitCost);
    }

    [Fact]
    public void A_count_that_empties_the_balance_takes_its_whole_remaining_cost()
    {
        // 30000 units worth 40000.00 average 1.3333, which comes to 39999.00.
        var balance = new StockBalanceState(30000m, 40000.00m, 2.00m);

        var adjusted = StockCosting.Adjust(balance, [-20000m, -10000m]);

        Assert.Equal([-40000.00m, 0m], adjusted.Costs);
    }

    // The ledger books each movement with a value, so the whole difference has to be on one line.
    [Theory]
    [InlineData(new[] { -20, 25 }, new[] { 0, 10 })]
    [InlineData(new[] { -25, 20 }, new[] { -10, 0 })]
    [InlineData(new[] { -3, -5, 2 }, new[] { 0, -12, 0 })]
    [InlineData(new[] { 3, -1, 3 }, new[] { 10, 0, 0 })]
    public void A_count_puts_the_worth_of_its_whole_difference_on_one_line(int[] differences, int[] costs)
    {
        var balance = new StockBalanceState(30m, 60.00m, 3.00m);

        var adjusted = StockCosting.Adjust(balance, [.. differences.Select(difference => (decimal)difference)]);

        Assert.Equal(costs.Select(cost => (decimal)cost), adjusted.Costs);
    }

    [Fact]
    public void An_average_below_a_cent_gives_no_line_of_a_shortage_a_gain()
    {
        var balance = new StockBalanceState(30000m, 1.60m, 0.0001m);

        var adjusted = StockCosting.Adjust(balance, [-10000m, -10000m, -10000m]);

        Assert.Equal([-1.60m, 0m, 0m], adjusted.Costs);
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
