using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Sales.Domain;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Tests;

/// <summary>What is paid, moved and sold of an order (plan 60, H5).</summary>
public sealed class OrderStatesTests
{
    private static readonly Guid Product = Guid.NewGuid();

    private static readonly OrderedPiece First = new(Guid.NewGuid(), Product, 4m, 25m, 0m);

    private static readonly OrderedPiece Second = new(Guid.NewGuid(), Product, 2m, 30m, 0m);

    [Theory]
    [InlineData(4, 2, "none")]
    [InlineData(3, 2, "part")]
    [InlineData(0, 2, "part")]
    [InlineData(0, 0, "full")]
    public void Sold_follows_what_is_still_open_on_every_line(int openFirst, int openSecond, string expected) =>
        Assert.Equal(
            expected,
            OrderStates.Sold(
                [First, Second],
                new Dictionary<Guid, decimal> { [First.LineId] = openFirst, [Second.LineId] = openSecond }));

    [Fact]
    public void An_order_without_goods_has_no_moved_state() => Assert.Null(OrderStates.Moved([], soldInFull: false, sent: false));

    [Fact]
    public void Goods_sold_in_full_that_nothing_was_sent_for_have_no_moved_state() =>
        Assert.Null(OrderStates.Moved([Goods(moved: 0m, left: 0m)], soldInFull: true, sent: false));

    [Theory]
    [InlineData(0, 0, 4, "none")]
    [InlineData(0, 4, 0, "none")]
    [InlineData(2, 0, 2, "part")]
    [InlineData(2, 2, 0, "part")]
    [InlineData(4, 0, 0, "full")]
    public void Moved_is_what_the_shop_has_taken_in(int moved, int inTransit, int left, string expected) =>
        Assert.Equal(expected, OrderStates.Moved([Goods(moved, left, inTransit)], soldInFull: false, sent: true));

    [Fact]
    public void Moved_is_part_while_one_product_still_waits() =>
        Assert.Equal("part", OrderStates.Moved([Goods(4m, 0m), Goods(0m, 1m)], soldInFull: false, sent: true));

    [Fact]
    public void Each_invoice_pays_no_more_than_its_order_part() =>
        Assert.Equal(
            85m,
            OrderStates.PaidAmount(10m, [new PaidInvoice(Paid: 170m, OrderPart: 50m), new PaidInvoice(Paid: 25m, OrderPart: 50m)]));

    [Fact]
    public void Money_given_back_beyond_what_was_paid_takes_nothing_from_the_rest() =>
        Assert.Equal(10m, OrderStates.PaidAmount(10m, [new PaidInvoice(Paid: -5m, OrderPart: 50m)]));

    [Theory]
    [InlineData(0, 100, false, "none")]
    [InlineData(1, 100, false, "part")]
    [InlineData(100, 100, false, "full")]
    [InlineData(120, 100, false, "full")]
    [InlineData(80, 100, true, "full")]
    [InlineData(0, 100, true, "full")]
    [InlineData(0, 0, false, "none")]
    public void Paid_is_full_at_the_orders_total_or_when_nothing_is_left_to_sell_or_owed(int paid, int total, bool settled, string expected) =>
        Assert.Equal(expected, OrderStates.Paid(paid, total, settled));

    // An order of 4 at 25.00. Each row: the line's part, pieces and gross; then what was returned, how many, and lowered by price.
    [Theory]
    [InlineData(100, 4, 100, 25, 1, 0, 75)] // a return at the order's price
    [InlineData(100, 4, 120, 0, 0, 20, 100)] // a raise taken back
    [InlineData(100, 4, 120, 0, 0, 40, 80)] // lowered below the order's price
    [InlineData(100, 4, 120, 30, 1, 0, 75)] // a return at a raised price
    [InlineData(100, 4, 125, 25, 1, 0, 75)] // a return from a line with an extra piece: the plan takes it off the order's
    [InlineData(100, 4, 125, 125, 5, 0, 0)] // all returned, the extra piece too
    [InlineData(80, 4, 80, 20, 1, 0, 60)] // a return of goods invoiced below the order's price
    public void Credits_take_from_a_lines_part_no_more_than_the_order_priced(
        int part, int quantity, int gross, int returned, int returnedQuantity, int lowered, int expected) =>
        Assert.Equal(
            expected,
            OrderPart.AfterCredits(
                new LinePart(part, quantity), gross, new LineCredit(returned, returnedQuantity, lowered), Rounding));

    private static readonly VatPolicy Rounding = new("AZ", VatRoundingMode.PerRateTotals, 2, MidpointRounding.AwayFromZero, []);

    private static ToSend Goods(decimal moved, decimal left, decimal inTransit = 0m) =>
        new(Guid.NewGuid(), null, 4m, moved, inTransit, left);
}
