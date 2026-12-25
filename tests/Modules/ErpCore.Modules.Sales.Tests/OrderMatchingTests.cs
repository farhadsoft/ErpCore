using ErpCore.Modules.Sales.Domain;

namespace ErpCore.Modules.Sales.Tests;

/// <summary>How sold lines take from an order's lines when a product is kept by series (plan 58, part B).</summary>
public sealed class OrderMatchingTests
{
    private static readonly Guid Product = Guid.NewGuid();

    private static readonly Guid Silver = Guid.NewGuid();

    private static readonly Guid Black = Guid.NewGuid();

    [Fact]
    public void At_one_price_a_value_sold_takes_its_own_order_line_before_an_earlier_one()
    {
        var silver = Ordered(3m, 10m, Silver);
        var black = Ordered(3m, 10m, Black);

        var open = OrderMatching.Open([silver, black], [[Sold(2m, 10m, Black)]]);

        Assert.Equal(3m, open[silver.LineId]);
        Assert.Equal(1m, open[black.LineId]);
    }

    [Fact]
    public void Another_value_sold_at_a_lines_low_price_uses_up_the_room_at_that_price()
    {
        var silver = Ordered(3m, 8m, Silver);
        var black = Ordered(3m, 10m, Black);

        // Black sold as the silver line priced it: the low price is used, so it cannot be sold at it a second time.
        var open = OrderMatching.Open([silver, black], [[Sold(3m, 8m, Black)]]);

        Assert.Equal(0m, open[silver.LineId]);
        Assert.Equal(3m, open[black.LineId]);
    }

    [Fact]
    public void A_value_that_is_not_on_the_order_takes_the_other_lines_in_line_order()
    {
        var silver = Ordered(3m, 10m, Silver);
        var black = Ordered(3m, 10m, Black);

        var open = OrderMatching.Open([silver, black], [[Sold(4m, 10m, Guid.NewGuid())]]);

        Assert.Equal(0m, open[silver.LineId]);
        Assert.Equal(2m, open[black.LineId]);
    }

    private static OrderedPiece Ordered(decimal quantity, decimal price, Guid value) =>
        new(Guid.NewGuid(), Product, quantity, price, 0m, value);

    private static SoldPiece Sold(decimal quantity, decimal price, Guid value) => new(Product, quantity, price, 0m, value);
}
