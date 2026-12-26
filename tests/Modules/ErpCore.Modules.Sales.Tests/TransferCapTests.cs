using ErpCore.Modules.Sales.Domain;

namespace ErpCore.Modules.Sales.Tests;

/// <summary>How much of an order may still be sent to its shop (plan 60, H1).</summary>
public sealed class TransferCapTests
{
    private static readonly Guid Product = Guid.NewGuid();

    private static readonly Guid Silver = Guid.NewGuid();

    private static readonly Guid Black = Guid.NewGuid();

    [Fact]
    public void Goods_sold_from_the_shops_own_stock_need_no_transfer()
    {
        var row = Single(10m, sold: 4m);

        Assert.Equal((10m, 0m, 0m, 6m), (row.Quantity, row.Moved, row.InTransit, row.Left));
    }

    [Fact]
    public void Goods_sent_and_then_sold_are_counted_once()
    {
        var row = Single(10m, sold: 3m, takenIn: 4m);

        Assert.Equal(6m, row.Left);
    }

    [Fact]
    public void More_sold_than_was_taken_in_counts_as_sold()
    {
        var row = Single(10m, sold: 7m, takenIn: 4m);

        Assert.Equal(3m, row.Left);
    }

    [Fact]
    public void Goods_on_the_way_are_not_sent_a_second_time()
    {
        var row = Single(10m, sold: 2m, takenIn: 1m, onTheWay: 5m);

        Assert.Equal((1m, 5m, 3m), (row.Moved, row.InTransit, row.Left));
    }

    [Fact]
    public void What_is_neither_taken_in_nor_on_the_way_may_be_sent_again()
    {
        // Ten were sent; six arrived and four were written off.
        var row = Single(10m, takenIn: 6m);

        Assert.Equal(4m, row.Left);
    }

    [Fact]
    public void Nothing_is_left_and_never_less_than_nothing()
    {
        Assert.Equal(0m, Single(10m, sold: 10m).Left);
        Assert.Equal(0m, Single(10m, sold: 8m, onTheWay: 5m).Left);
    }

    [Fact]
    public void Two_lines_of_one_product_are_counted_together()
    {
        var rows = TransferCap.Of(
            [Ordered(3m), Ordered(4m)],
            [[Sold(5m)]],
            [new SentPiece(Product, null, 0m, 1m)]);

        var row = Assert.Single(rows);
        Assert.Equal((7m, 1m), (row.Quantity, row.Left));
    }

    [Fact]
    public void Each_value_of_an_order_has_its_own_cap()
    {
        var rows = TransferCap.Of(
            [Ordered(3m, Silver), Ordered(3m, Black)],
            [[Sold(1m, Black)]],
            [new SentPiece(Product, Silver, 0m, 2m)]);

        Assert.Equal(
            [(Silver, 1m), (Black, 2m)],
            rows.Select(row => (row.CharacteristicId!.Value, row.Left)));
    }

    [Fact]
    public void A_line_that_names_no_value_takes_what_no_line_names()
    {
        var rows = TransferCap.Of(
            [Ordered(3m, Silver), Ordered(5m)],
            [],
            [new SentPiece(Product, Black, 2m, 0m)]);

        Assert.Equal(
            [((Guid?)Silver, 3m), (null, 3m)],
            rows.Select(row => (row.CharacteristicId, row.Left)));
    }

    [Fact]
    public void A_transfer_that_carries_no_value_counts_against_the_product_as_a_whole()
    {
        var rows = TransferCap.Of(
            [Ordered(3m, Silver), Ordered(3m, Black)],
            [],
            [new SentPiece(Product, null, 4m, 0m)]);

        var row = Assert.Single(rows);
        Assert.Equal((null, 6m, 2m), (row.CharacteristicId, row.Quantity, row.Left));
    }

    [Fact]
    public void A_request_that_names_no_value_counts_against_the_product_as_a_whole()
    {
        var rows = TransferCap.Of(
            [Ordered(3m, Silver), Ordered(3m, Black)],
            [],
            [new SentPiece(Product, Silver, 0m, 2m)],
            new HashSet<Guid> { Product });

        var row = Assert.Single(rows);
        Assert.Equal((null, 4m), (row.CharacteristicId, row.Left));
    }

    private static ToSend Single(decimal ordered, decimal sold = 0m, decimal takenIn = 0m, decimal onTheWay = 0m) =>
        Assert.Single(TransferCap.Of(
            [Ordered(ordered)],
            sold == 0m ? [] : [[Sold(sold)]],
            takenIn == 0m && onTheWay == 0m ? [] : [new SentPiece(Product, null, takenIn, onTheWay)]));

    private static OrderedPiece Ordered(decimal quantity, Guid? value = null) =>
        new(Guid.NewGuid(), Product, quantity, 10m, 0m, value);

    private static SoldPiece Sold(decimal quantity, Guid? value = null) => new(Product, quantity, 10m, 0m, value);
}
