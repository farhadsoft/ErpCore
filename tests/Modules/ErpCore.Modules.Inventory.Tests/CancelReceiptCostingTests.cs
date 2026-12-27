using ErpCore.Modules.Inventory.Domain;
using Xunit;

namespace ErpCore.Modules.Inventory.Tests;

/// <summary>The five cases of plan section 4: what a cancelled receipt takes out of the balance, and what stays for cost of goods.</summary>
public sealed class CancelReceiptCostingTests
{
    // Case, stock before (Q, T), receipt (q, c), value out v, left d = c - v, quantity after.
    [Theory]
    [InlineData(20, 1100, 10, 1000, 1000, 0, 10)]
    [InlineData(150, 750, 100, 500, 500, 0, 50)]
    [InlineData(10, 150, 10, 200, 150, 50, 0)]
    [InlineData(10, 150, 10, 100, 150, -50, 0)]
    [InlineData(6, 60, 1, 100, 60, 40, 5)]
    public void The_five_cases_take_out_what_the_plan_says(
        double stockQuantity, double stockValue, double quantity, double cost, double value, double difference, double quantityAfter)
    {
        var (balance, taken, _) = StockCosting.CancelReceipt(
            new StockBalanceState((decimal)stockQuantity, (decimal)stockValue, 5m), (decimal)quantity, (decimal)cost);

        Assert.Equal((decimal)value, taken);
        Assert.Equal((decimal)difference, (decimal)cost - taken);
        Assert.Equal((decimal)quantityAfter, balance.Quantity);
        Assert.Equal((decimal)stockValue - taken, balance.TotalCost);
    }

    [Fact]
    public void Two_lines_of_one_product_cancel_like_one_line_of_their_sums()
    {
        // Stock 6 / 60; lines 1 x 100 and 1 x 50 are one product of 2 units costing 150 together: v = 60, d = 90.
        var (balance, value, unitCost) = StockCosting.CancelReceipt(new StockBalanceState(6m, 60m, 5m), 2m, 150m);

        Assert.Equal(60m, value);
        Assert.Equal(90m, 150m - value);
        Assert.Equal(4m, balance.Quantity);
        Assert.Equal(0m, balance.TotalCost);
        Assert.Equal(30m, unitCost);
    }

    [Fact]
    public void The_unit_cost_is_rounded_to_four_decimals_away_from_zero()
    {
        var (_, _, unitCost) = StockCosting.CancelReceipt(new StockBalanceState(10m, 100m, 1m), 3m, 10m);

        Assert.Equal(3.3333m, unitCost);
    }

    [Fact]
    public void An_emptied_balance_with_a_negative_value_takes_that_value_back()
    {
        // The service refuses this (R6) before it calls; the function itself stays exact.
        var (balance, value, _) = StockCosting.CancelReceipt(new StockBalanceState(2m, -4m, 1m), 2m, 10m);

        Assert.Equal(-4m, value);
        Assert.Equal(0m, balance.TotalCost);
    }
}
