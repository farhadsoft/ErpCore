using ErpCore.Modules.Inventory.Domain;

namespace ErpCore.Modules.Inventory.Tests;

/// <summary>What confirming a return, taking back what never arrived and writing off write, and the input they refuse.</summary>
public sealed class TransferClosingTests
{
    private const string MoreThanOpen = "inventory.transfer_more_than_open";
    private const string Invalid = "inventory.request_invalid";

    private static SentLine Line(decimal quantity, decimal cost, decimal closed = 0m, decimal goingBack = 0m) =>
        new(StockMovementId.New(), Guid.NewGuid(), quantity, cost, new SentLineProgress(closed, goingBack));

    private static TransferReturnInput Back(params (int LineNo, decimal Quantity)[] lines) =>
        new([.. lines.Select(line => new TransferReturnLineInput(line.LineNo, line.Quantity))], Note: null);

    private static TransferWriteOffInput Lost(params (int LineNo, decimal NeverArrived, decimal GoingBack)[] lines) =>
        new([.. lines.Select(line => new TransferWriteOffLineInput(line.LineNo, line.NeverArrived, line.GoingBack))], Note: null);

    [Fact]
    public void A_confirmed_return_takes_at_most_what_is_going_back_and_at_its_part_of_the_cost()
    {
        var line = Line(5m, 50m, closed: 1m, goingBack: 2m);

        var row = Assert.Single(TransferClosing.ConfirmReturn([line], Back((1, 2m))).Value);

        Assert.Equal((TransferOutcomes.BackMarked, 2m, 20m), (row.Outcome, row.Quantity, row.Cost));
        Assert.Equal(MoreThanOpen, TransferClosing.ConfirmReturn([line], Back((1, 3m))).Error!.Code);
    }

    [Fact]
    public void Taking_back_what_never_arrived_cannot_take_what_is_going_back()
    {
        var line = Line(5m, 50m, closed: 1m, goingBack: 2m);

        var row = Assert.Single(TransferClosing.ReturnUnarrived([line], Back((1, 2m))).Value);

        Assert.Equal((TransferOutcomes.BackUnmarked, 2m, 20m), (row.Outcome, row.Quantity, row.Cost));
        Assert.Equal(MoreThanOpen, TransferClosing.ReturnUnarrived([line], Back((1, 3m))).Error!.Code);
    }

    [Fact]
    public void A_write_off_takes_each_of_the_two_quantities_from_its_own_side_and_one_running_total()
    {
        var line = Line(3m, 10m, goingBack: 1m);

        var rows = TransferClosing.WriteOff([line], Lost((1, 2m, 1m))).Value;

        Assert.Equal(
            [(TransferOutcomes.LostOpen, 2m, 6.67m), (TransferOutcomes.LostGoingBack, 1m, 3.33m)],
            rows.Select(row => (row.Outcome, row.Quantity, row.Cost)));
        Assert.Equal(MoreThanOpen, TransferClosing.WriteOff([line], Lost((1, 3m, 0m))).Error!.Code);
        Assert.Equal(MoreThanOpen, TransferClosing.WriteOff([line], Lost((1, 0m, 2m))).Error!.Code);
    }

    [Fact]
    public void A_write_off_of_nothing_going_back_leaves_the_returned_goods_alone()
    {
        var line = Line(4m, 40m, goingBack: 3m);

        var row = Assert.Single(TransferClosing.WriteOff([line], Lost((1, 1m, 0m))).Value);

        Assert.Equal((TransferOutcomes.LostOpen, 1m), (row.Outcome, row.Quantity));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void A_line_the_transfer_does_not_have_is_refused(int lineNo)
    {
        var line = Line(3m, 10m);

        Assert.Equal(Invalid, TransferClosing.ReturnUnarrived([line], Back((lineNo, 1m))).Error!.Code);
    }

    [Fact]
    public void A_line_entered_twice_nothing_entered_and_a_negative_quantity_are_refused()
    {
        var line = Line(3m, 10m);

        Assert.Equal(Invalid, TransferClosing.ReturnUnarrived([line], Back((1, 1m), (1, 1m))).Error!.Code);
        Assert.Equal(Invalid, TransferClosing.ReturnUnarrived([line], Back()).Error!.Code);
        Assert.Equal(Invalid, TransferClosing.ReturnUnarrived([line], Back((1, 0m))).Error!.Code);
        Assert.False(TransferClosing.ReturnUnarrived([line], Back((1, -1m))).IsSuccess);
        Assert.False(TransferClosing.ReturnUnarrived([line], Back((1, 0.00001m))).IsSuccess);
        Assert.False(TransferClosing.WriteOff([line], Lost((1, 1m, -1m))).IsSuccess);
    }

    [Fact]
    public void Two_sent_lines_of_one_product_are_closed_each_at_its_own_cost()
    {
        var product = Guid.NewGuid();
        SentLine[] sent =
        [
            Line(2m, 10m) with { ProductId = product },
            Line(2m, 30m) with { ProductId = product },
        ];

        var rows = TransferClosing.ReturnUnarrived(sent, Back((2, 1m), (1, 2m))).Value;

        Assert.Equal(
            [(sent[0].MovementId, 2m, 10m), (sent[1].MovementId, 1m, 15m)],
            rows.Select(row => (row.Line!.MovementId, row.Quantity, row.Cost)));
    }

    [Fact]
    public void More_lines_than_a_document_holds_are_refused_in_one_sentence()
    {
        SentLine[] sent = [Line(5m, 50m)];

        var refused = TransferClosing.ReturnUnarrived(sent, Back([.. Enumerable.Range(1, 501).Select(line => (line, 1m))])).Error!;

        Assert.Equal("A document has at most 500 lines.", refused.Message);
    }

    [Fact]
    public void Every_fault_is_said_at_once_under_its_line_and_product()
    {
        SentLine[] sent = [Line(5m, 50m) with { Product = "F-1 Flour" }, Line(2m, 2m) with { Product = "S-1 Sugar" }];

        var refused = TransferClosing.ReturnUnarrived(sent, Back((1, 6m), (2, 3m))).Error!;

        Assert.Equal(MoreThanOpen, refused.Code);
        Assert.Contains("Line 1, F-1 Flour: 6 is entered as never arrived, only 5 can be.", refused.Message, StringComparison.Ordinal);
        Assert.Contains("Line 2, S-1 Sugar: 3 is entered as never arrived, only 2 can be.", refused.Message, StringComparison.Ordinal);
        Assert.Equal(["/lines/0/quantity", "/lines/1/quantity"], refused.Fields!.Keys.Order(StringComparer.Ordinal));
    }
}
