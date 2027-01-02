using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Sales.Domain;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Tests;

/// <summary>How much of an invoice the money taken on its order may pay: its goods still open on the order, at no more than the order's price.</summary>
public sealed class OrderPartTests
{
    private static readonly Guid Product = Guid.NewGuid();

    private static readonly Guid Other = Guid.NewGuid();

    private static readonly VatPolicy Policy = new(
        "PL",
        VatRoundingMode.PerRateTotals,
        2,
        MidpointRounding.AwayFromZero,
        [
            new VatRateDto("23", 23m, VatCategory.Taxable, null, new DateOnly(2020, 1, 1), null),
            new VatRateDto("np", 0m, VatCategory.NotSubject, null, new DateOnly(2020, 1, 1), null),
        ]);

    [Fact]
    public void More_goods_at_a_higher_price_count_as_the_order_priced_what_it_had() =>
        Assert.Equal(100m, Part([Ordered(10m, 10m)], [], [Billed(15m, 12m)]));

    [Fact]
    public void A_lower_price_on_the_invoice_counts_as_the_invoice_priced_it() =>
        Assert.Equal(80m, Part([Ordered(10m, 10m)], [], [Billed(15m, 8m)]));

    /// <summary>An order saved before the amount limit (GH #1830) does not stop an invoice that fits.</summary>
    [Fact]
    public void An_order_worth_more_than_the_books_hold_counts_as_the_invoice_priced_it() =>
        Assert.Equal(20m, Part([Ordered(2m, 9_000_000_000_000_000m)], [], [Billed(3m, 10m)]));

    [Fact]
    public void A_discount_counts_as_a_lower_price()
    {
        Assert.Equal(45m, Part([Ordered(5m, 10m)], [], [Billed(8m, 10m, discount: 10m)]));
        Assert.Equal(45m, Part([Ordered(5m, 10m, discount: 10m)], [], [Billed(5m, 10m)]));
    }

    [Fact]
    public void Goods_that_are_not_on_the_order_count_nothing()
    {
        Assert.Equal(0m, Part([Ordered(10m, 10m)], [], [Billed(10m, 10m, product: Other)]));
        Assert.Equal(20m, Part([Ordered(10m, 10m)], [], [Billed(10m, 10m, product: Other), Billed(2m, 10m)]));
    }

    [Fact]
    public void Two_invoices_of_one_order_share_its_goods_in_the_order_they_are_posted()
    {
        IReadOnlyList<OrderedPiece> order = [Ordered(10m, 10m)];
        BilledLine first = Billed(5m, 10m), grown = Billed(10m, 10m);

        Assert.Equal((50m, 50m), (Part(order, [], [first]), Part(order, [first], [grown])));
        Assert.Equal((100m, 0m), (Part(order, [], [grown]), Part(order, [grown], [first])));
    }

    [Fact]
    public void Two_lines_of_one_product_match_by_price_before_line_order()
    {
        // Without the price first, the dear line would take the cheap goods and the cheap line the dear ones: 20 + 20.
        Assert.Equal(80m, Part([Ordered(2m, 10m), Ordered(2m, 30m)], [], [Billed(2m, 30m), Billed(2m, 10m)]));
    }

    [Fact]
    public void One_invoice_line_may_sell_two_order_lines() =>
        Assert.Equal(2m * 10m + 2m * 15m, Part([Ordered(2m, 10m), Ordered(2m, 20m)], [], [Billed(4m, 15m)]));

    [Fact]
    public void A_part_of_a_line_carries_its_vat() =>
        Assert.Equal(81.99m, Part([Ordered(2m, 33.33m)], [], [Billed(3m, 33.33m, vat: "23", gross: 122.99m)]));

    [Fact]
    public void A_line_wholly_of_the_order_counts_as_the_invoice_states_it() =>
        Assert.Equal(122.99m, Part([Ordered(3m, 33.33m)], [], [Billed(3m, 33.33m, vat: "23", gross: 122.99m)]));

    [Fact]
    public void A_line_wholly_of_two_order_lines_leaves_no_cent_of_rounding_over() =>
        Assert.Equal(0.67m, Part([Ordered(1m, 0.334m), Ordered(1m, 0.334m)], [], [Billed(2m, 0.334m, gross: 0.67m)]));

    [Fact]
    public void Pieces_rounded_one_by_one_never_pass_the_invoice() =>
        Assert.Equal(0.67m, Part([Ordered(1m, 0.335m), Ordered(1m, 0.335m)], [], [Billed(2m, 0.336m, gross: 0.67m)]));

    [Fact]
    public void An_invoice_given_away_counts_nothing() =>
        Assert.Equal(0m, Part([Ordered(2m, 10m)], [], [Billed(2m, 0m)]));

    [Fact]
    public void A_series_takes_its_own_order_line_at_one_price()
    {
        Guid silver = Guid.NewGuid(), black = Guid.NewGuid();
        IReadOnlyList<OrderedPiece> order = [Ordered(2m, 10m, series: silver), Ordered(2m, 10m, series: black)];
        var posted = Billed(2m, 10m, series: black);

        var matched = Assert.Single(OrderMatching.Match(order, [[posted.Sold]], [Billed(3m, 10m, series: black).Sold]));

        Assert.Equal((0, order[0], 2m), (matched.Index, matched.Line, matched.Quantity));
        Assert.Equal(20m, Part(order, [posted], [Billed(3m, 10m, series: black)]));
    }

    private static decimal Part(IReadOnlyList<OrderedPiece> order, IReadOnlyList<BilledLine> posted, IReadOnlyList<BilledLine> invoice)
    {
        var part = OrderPart.Calculate(order, posted.Select(line => (IReadOnlyList<SoldPiece>)[line.Sold]), invoice, Policy, new Currency("PLN"));
        Assert.True(part.IsSuccess, part.Error?.Message);
        return part.Value;
    }

    private static OrderedPiece Ordered(decimal quantity, decimal price, decimal discount = 0m, Guid? series = null) =>
        new(Guid.NewGuid(), Product, quantity, price, discount, series);

    private static BilledLine Billed(
        decimal quantity,
        decimal price,
        decimal discount = 0m,
        Guid? product = null,
        string vat = "np",
        decimal? gross = null,
        Guid? series = null) =>
        new(
            new SoldPiece(product ?? Product, quantity, price, discount, series),
            vat,
            vat == "np" ? VatCategory.NotSubject : VatCategory.Taxable,
            gross ?? quantity * price * (1m - (discount / 100m)));
}
