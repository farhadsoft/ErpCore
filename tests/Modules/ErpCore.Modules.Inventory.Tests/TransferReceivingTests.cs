using ErpCore.Modules.Inventory.Domain;

namespace ErpCore.Modules.Inventory.Tests;

/// <summary>What a receipt of a transfer on the way writes, and the input it refuses.</summary>
public sealed class TransferReceivingTests
{
    private static SentLine Line(decimal quantity, decimal cost, decimal closed = 0m, decimal goingBack = 0m) =>
        new(StockMovementId.New(), Guid.NewGuid(), quantity, cost, new SentLineProgress(closed, goingBack));

    private static TransferReceiptLineInput Entry(
        int lineNo = 1,
        decimal good = 0m,
        decimal damagedIn = 0m,
        decimal damagedBack = 0m,
        decimal extra = 0m,
        string? reason = null) =>
        new(lineNo, good, damagedIn, damagedBack, extra, reason, Note: null);

    private static TransferReceiptInput Input(params TransferReceiptLineInput[] lines) => new(lines, [], Note: null);

    [Theory]
    [InlineData(3, "10.00", "3.33", "3.34", "3.33")]
    [InlineData(4, "0.02", "0.01", "0.00", "0.01", "0.00")]
    [InlineData(4, "-0.02", "-0.01", "0.00", "-0.01", "0.00")]
    public void Parts_taken_one_unit_at_a_time_add_up_to_the_sent_cost_by_the_running_total(int units, string total, params string[] parts)
    {
        var cost = Money(total);

        var taken = Enumerable.Range(1, units)
            .Select(unit => StockCosting.ClosedCost(cost, units, unit) - StockCosting.ClosedCost(cost, units, unit - 1))
            .ToList();

        Assert.Equal(parts.Select(Money), taken);
        Assert.Equal(cost, taken.Sum());
    }

    [Fact]
    public void Receipts_of_one_unit_each_take_the_sent_cost_by_the_running_total_and_not_each_part_alone()
    {
        var line = Line(3m, 10.00m);
        var costs = new List<decimal>();

        for (var unit = 0; unit < 3; unit++)
        {
            var row = TransferReceiving.Plan([line], Input(Entry(good: 1m))).Value[0];
            costs.Add(row.Cost);
            line = line with { Progress = new SentLineProgress(line.Progress.Closed + row.Quantity, GoingBack: 0m) };
        }

        Assert.Equal([3.33m, 3.34m, 3.33m], costs);
    }

    [Fact]
    public void A_closed_cost_of_a_very_large_line_does_not_overflow()
    {
        var cost = StockCosting.ClosedCost(decimal.MaxValue / 2m, 1_000m, 999m);

        Assert.InRange(cost, 0m, decimal.MaxValue / 2m);
    }

    [Fact]
    public void Good_and_damaged_goods_are_taken_in_and_the_rest_stays_on_the_way()
    {
        var line = Line(10m, 100m);

        var rows = TransferReceiving.Plan([line], Input(Entry(good: 5m, damagedIn: 2m, damagedBack: 1m))).Value;

        Assert.Equal(
            [
                (TransferOutcomes.Good, 5m, 50m),
                (TransferOutcomes.DamagedIn, 2m, 20m),
                (TransferOutcomes.DamagedBack, 1m, 0m),
                (TransferOutcomes.Short, 2m, 0m),
            ],
            rows.Select(row => (row.Outcome, row.Quantity, row.Cost)));
        var after = SentLineProgress.Of(rows.Select(row => (row.Outcome, row.Quantity)));
        Assert.Equal(new SentLineProgress(Closed: 7m, GoingBack: 1m), after);
        var sent = line with { Progress = after };
        Assert.Equal((3m, 2m), (sent.Open, sent.Expected));
    }

    [Fact]
    public void A_late_arrival_takes_the_rest_of_the_cost_and_what_is_above_it_is_only_noted()
    {
        var line = Line(3m, 10m, closed: 1m);

        var rows = TransferReceiving.Plan([line], Input(Entry(good: 2m, extra: 4m))).Value;

        Assert.Equal(
            [(TransferOutcomes.Good, 2m, 6.67m), (TransferOutcomes.Extra, 4m, 0m)],
            rows.Select(row => (row.Outcome, row.Quantity, row.Cost)));
    }

    [Fact]
    public void Two_sent_lines_of_one_product_are_received_each_by_its_own_number()
    {
        var product = Guid.NewGuid();
        var first = Line(2m, 20m) with { ProductId = product };
        var second = Line(2m, 30m) with { ProductId = product };

        var rows = TransferReceiving.Plan([first, second], Input(Entry(2, good: 2m), Entry(1, good: 1m))).Value;

        Assert.Equal(
            [(first.MovementId, TransferOutcomes.Good, 1m, 10m), (first.MovementId, TransferOutcomes.Short, 1m, 0m),
                (second.MovementId, TransferOutcomes.Good, 2m, 30m)],
            rows.Select(row => (row.Line!.MovementId, row.Outcome, row.Quantity, row.Cost)));
    }

    [Fact]
    public void A_wrong_item_is_a_row_of_its_own_and_its_expected_line_stays_open()
    {
        var item = Guid.NewGuid();
        var input = new TransferReceiptInput(
            [Entry(reason: TransferReasons.WrongGoods)], [new TransferWrongItemInput(item, 1m, "  other size ")], Note: null);

        var rows = TransferReceiving.Plan([Line(1m, 5m)], input).Value;

        Assert.Equal((TransferOutcomes.Short, TransferReasons.WrongGoods, 0m), (rows[0].Outcome, rows[0].Reason, rows[0].Cost));
        Assert.Equal(
            (item, TransferOutcomes.Extra, TransferReasons.WrongGoods, "other size"),
            (rows[1].ProductId, rows[1].Outcome, rows[1].Reason, rows[1].Note));
        Assert.Null(rows[1].Line);
    }

    [Theory]
    [InlineData("noLines", "inventory.request_invalid")]
    [InlineData("lineMissing", "inventory.request_invalid")]
    [InlineData("lineTwice", "inventory.request_invalid")]
    [InlineData("noSuchLine", "inventory.request_invalid")]
    [InlineData("lineZero", "inventory.request_invalid")]
    [InlineData("negative", "inventory.request_invalid")]
    [InlineData("fiveDecimals", "inventory.request_invalid")]
    [InlineData("extraBeforeFull", "inventory.request_invalid")]
    [InlineData("unknownReason", "inventory.request_invalid")]
    [InlineData("moreThanOpen", "inventory.transfer_more_than_open")]
    [InlineData("goingBackIsNotExpected", "inventory.transfer_more_than_open")]
    [InlineData("zeroWrongItem", "inventory.request_invalid")]
    [InlineData("longNote", "inventory.request_invalid")]
    [InlineData("nulInNote", "inventory.request_invalid")]
    [InlineData("overrideInLineNote", "inventory.request_invalid")]
    [InlineData("zeroWidthInWrongItemNote", "inventory.request_invalid")]
    public void Input_that_does_not_fit_the_transfer_is_refused(string @case, string code)
    {
        SentLine[] sent = @case == "goingBackIsNotExpected"
            ? [Line(5m, 50m, goingBack: 2m), Line(1m, 1m)]
            : [Line(5m, 50m), Line(1m, 1m)];
        var whole = Entry(2, good: 1m);
        var input = @case switch
        {
            "noLines" => Input(),
            "lineMissing" => Input(Entry(1, good: 1m)),
            "lineTwice" => Input(Entry(1, good: 1m), Entry(1, good: 1m), whole),
            "noSuchLine" => Input(Entry(1), whole, Entry(3)),
            "lineZero" => Input(Entry(0), Entry(1), whole),
            "negative" => Input(Entry(1, good: -1m), whole),
            "fiveDecimals" => Input(Entry(1, good: 0.00001m), whole),
            "extraBeforeFull" => Input(Entry(1, good: 4m, extra: 1m), whole),
            "unknownReason" => Input(Entry(1, reason: TransferReasons.Damaged), whole),
            "moreThanOpen" => Input(Entry(1, good: 4m, damagedBack: 2m), whole),
            "goingBackIsNotExpected" => Input(Entry(1, good: 4m), whole),
            "zeroWrongItem" => new TransferReceiptInput(
                [Entry(1), whole], [new TransferWrongItemInput(Guid.NewGuid(), 0m, null)], null),
            "nulInNote" => new TransferReceiptInput([Entry(1), whole], [], "a\0b"),
            "overrideInLineNote" => Input(Entry(1) with { Note = "box \u202E torn" }, whole),
            "zeroWidthInWrongItemNote" => new TransferReceiptInput(
                [Entry(1), whole], [new TransferWrongItemInput(Guid.NewGuid(), 1m, "other\u200Bsize")], null),
            _ => new TransferReceiptInput([Entry(1), whole], [], new string('n', TransferReceiving.NoteLength + 1)),
        };

        var planned = TransferReceiving.Plan(sent, input);

        Assert.True(planned.IsFailure);
        Assert.Equal(code, planned.Error!.Code);
    }

    [Fact]
    public void More_lines_than_a_document_holds_are_refused_in_one_sentence()
    {
        SentLine[] sent = [Line(5m, 50m)];

        var refused = TransferReceiving.Plan(sent, Input([.. Enumerable.Range(1, 501).Select(line => Entry(line))])).Error!;

        Assert.Equal("A document has at most 500 lines.", refused.Message);
    }

    [Fact]
    public void Every_fault_is_said_at_once_under_its_line_and_product()
    {
        SentLine[] sent = [Line(5m, 50m) with { Product = "F-1 Flour" }, Line(2m, 2m) with { Product = "S-1 Sugar" }, Line(1m, 1m)];

        var refused = TransferReceiving.Plan(sent, Input(Entry(1, good: 6m), Entry(2, good: 1m, extra: 1m), Entry(9))).Error!;

        Assert.Equal("inventory.transfer_more_than_open", refused.Code);
        Assert.Contains("Line 1, F-1 Flour: 6 is entered, only 5 is still on the way", refused.Message, StringComparison.Ordinal);
        Assert.Contains("Line 2, S-1 Sugar: extra is what came above", refused.Message, StringComparison.Ordinal);
        Assert.Contains("The transfer has no line 9: its lines are numbered from 1 to 3.", refused.Message, StringComparison.Ordinal);
        Assert.Contains("Line 3: not entered.", refused.Message, StringComparison.Ordinal);
        Assert.Equal(
            ["/lines", "/lines/0/good", "/lines/1/extra", "/lines/2/lineNo"],
            refused.Fields!.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_transfer_with_nothing_left_writes_no_receipt()
    {
        var planned = TransferReceiving.Plan([Line(2m, 4m, closed: 2m)], Input(Entry()));

        Assert.True(planned.IsFailure);
    }

    private static decimal Money(string value) => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
}
