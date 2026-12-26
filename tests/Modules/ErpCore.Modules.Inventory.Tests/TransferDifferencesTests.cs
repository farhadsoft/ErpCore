using ErpCore.Modules.Inventory.Domain;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Tests;

/// <summary>The rows of the report of transfer differences and losses (decision 57; transfer plan 3.11 and test 15).</summary>
public sealed class TransferDifferencesTests
{
    /// <summary>One transfer: its sent lines and the actions so far, each planned by the rules the server posts with.</summary>
    private sealed class Transfer
    {
        private readonly TenantId _tenant = TenantId.New();
        private readonly StockDocumentId _document = StockDocumentId.New();
        private readonly List<SentLine> _sent;
        private readonly List<StockTransferReceipt> _receipts = [];
        private readonly List<StockTransferReceiptLine> _rows = [];

        public Transfer(params decimal[] quantities) =>
            _sent = [.. quantities.Select(quantity => new SentLine(StockMovementId.New(), Guid.NewGuid(), quantity, quantity * 10m, default))];

        public IReadOnlyList<SentLine> Sent => _sent;

        public Transfer Receive(
            int day, decimal good = 0m, decimal damagedIn = 0m, decimal damagedBack = 0m, decimal extra = 0m, string? reason = null, string? note = null) =>
            Add(day, TransferReceiptKinds.Received, TransferReceiving.Plan(
                _sent, new TransferReceiptInput([new(1, good, damagedIn, damagedBack, extra, reason, note)], [], Note: null)));

        public Transfer ReceiveWithWrongItem(int day, decimal good, Guid item, decimal quantity) =>
            Add(day, TransferReceiptKinds.Received, TransferReceiving.Plan(
                _sent, new TransferReceiptInput([new(1, good, 0m, 0m, 0m, TransferReasons.WrongGoods, null)], [new(item, quantity, "Came instead")], null)));

        public Transfer ConfirmReturn(int day, decimal quantity) =>
            Add(day, TransferReceiptKinds.Returned, TransferClosing.ConfirmReturn(_sent, new TransferReturnInput([new(1, quantity)], null)));

        public Transfer TakeBack(int day, decimal quantity) =>
            Add(day, TransferReceiptKinds.Returned, TransferClosing.ReturnUnarrived(_sent, new TransferReturnInput([new(1, quantity)], null)));

        public Transfer WriteOff(int day, decimal neverArrived, decimal goingBack) =>
            Add(day, TransferReceiptKinds.WrittenOff, TransferClosing.WriteOff(_sent, new TransferWriteOffInput([new(1, neverArrived, goingBack)], null)));

        public IReadOnlyList<TransferDifference> Report() => TransferDifferences.Of(_sent, _receipts, _rows);

        private Transfer Add(int day, string kind, Result<IReadOnlyList<TransferOutcomeRow>> planned)
        {
            var at = new DateTimeOffset(2026, 12, day, 9, 0, 0, TimeSpan.Zero);
            var receipt = StockTransferReceipt.Create(
                _tenant, _document, kind, new DateOnly(2026, 12, day), null, at, Guid.NewGuid(), $"day {day}", null);
            _receipts.Add(receipt);
            foreach (var row in planned.Value)
            {
                _rows.Add(StockTransferReceiptLine.Create(
                    _tenant, receipt.Id, row.Line?.MovementId, row.ProductId, row.Outcome, row.Quantity, row.Cost, row.Reason, row.Note));
                if (row.Line is { } line)
                {
                    var index = _sent.FindIndex(sent => sent.MovementId == line.MovementId);
                    var progress = SentLineProgress.Of(
                        _rows.Where(written => written.SentMovementId == line.MovementId).Select(written => (written.Outcome, written.Quantity)));
                    _sent[index] = _sent[index] with { Progress = progress };
                }
            }

            return this;
        }
    }

    private static void Holds(
        TransferDifferenceFigures figures,
        decimal missing,
        decimal damaged,
        decimal takenIn,
        decimal sentBack,
        decimal writtenOff,
        decimal stillOpen)
    {
        Assert.Equal(
            (missing, damaged, takenIn, sentBack, writtenOff, stillOpen),
            (figures.Short, figures.Damaged, figures.TakenIn, figures.SentBack, figures.WrittenOff, figures.StillOpen));
        Assert.Equal(figures.Short + figures.Damaged, figures.TakenIn + figures.SentBack + figures.WrittenOff + figures.StillOpen);
    }

    [Fact]
    public void A_line_closed_in_three_steps_adds_up()
    {
        var transfer = new Transfer(20m)
            .Receive(1, good: 12m, damagedIn: 2m, damagedBack: 3m, note: "Wet boxes")
            .Receive(2, good: 1m, damagedBack: 1m)
            .ConfirmReturn(3, 2m)
            .WriteOff(4, neverArrived: 1m, goingBack: 2m);

        var row = Assert.Single(transfer.Report());

        Holds(row.Figures!, missing: 3m, damaged: 5m, takenIn: 3m, sentBack: 2m, writtenOff: 3m, stillOpen: 0m);
        Assert.Equal(0m, row.Figures!.NeverArrived);
        Assert.Equal([TransferReasons.Short, TransferReasons.Damaged], row.Reasons);
        Assert.Equal("Wet boxes", row.Note);
        // Money only where it moved: 2 damaged taken in at the first receipt and 1 good later, 2 back, 3 lost.
        Assert.Equal((30m, 20m, 30m, 0m), (row.Figures.TakenInCost, row.Figures.SentBackCost, row.Figures.WrittenOffCost, row.Figures.StillOpenCost));
        Assert.Equal((TransferDifferenceActions.Received, "day 1"), (row.Recorded.Action, row.Recorded.By));
        Assert.Equal((TransferDifferenceActions.WrittenOff, "day 4"), (row.Last!.Action, row.Last.By));
        Assert.Equal(new DateOnly(2026, 12, 4), row.WrittenOffOn);
    }

    [Fact]
    public void A_late_damaged_unit_is_counted_once_and_one_sent_back_is_not_taken_in()
    {
        var transfer = new Transfer(10m)
            .Receive(1, good: 8m)
            .Receive(2, damagedIn: 1m, damagedBack: 1m);

        var row = Assert.Single(transfer.Report());

        Holds(row.Figures!, missing: 2m, damaged: 0m, takenIn: 1m, sentBack: 0m, writtenOff: 0m, stillOpen: 1m);
        Assert.Equal((1m, 10m), (row.Figures!.GoingBack, row.Figures.StillOpenCost));
        Assert.Equal(TransferDifferenceActions.Received, row.Last!.Action);
    }

    [Fact]
    public void Goods_the_sender_takes_back_unconfirmed_are_marked()
    {
        var transfer = new Transfer(10m).Receive(1, good: 6m).TakeBack(2, 4m);

        var row = Assert.Single(transfer.Report());

        Holds(row.Figures!, missing: 4m, damaged: 0m, takenIn: 0m, sentBack: 4m, writtenOff: 0m, stillOpen: 0m);
        Assert.Equal(4m, row.Figures!.NeverArrived);
        Assert.Equal(TransferDifferenceActions.Returned, row.Last!.Action);
    }

    [Fact]
    public void A_line_that_only_waits_or_arrived_in_full_is_no_difference()
    {
        Assert.Empty(new Transfer(10m).Report());
        Assert.Empty(new Transfer(10m).Receive(1, good: 10m).Report());
    }

    [Fact]
    public void With_no_receipt_a_write_off_leaves_all_of_the_line_short()
    {
        var row = Assert.Single(new Transfer(10m).WriteOff(1, neverArrived: 3m, goingBack: 0m).Report());

        Holds(row.Figures!, missing: 10m, damaged: 0m, takenIn: 0m, sentBack: 0m, writtenOff: 3m, stillOpen: 7m);
        Assert.Equal([TransferReasons.Short], row.Reasons);
        Assert.Equal(TransferDifferenceActions.WrittenOff, row.Recorded.Action);
        Assert.Null(row.Last);
    }

    [Fact]
    public void Goods_taken_back_before_the_receipt_stay_a_difference_after_the_rest_arrives()
    {
        var row = Assert.Single(new Transfer(10m).TakeBack(1, 4m).Receive(2, good: 6m).Report());

        Holds(row.Figures!, missing: 4m, damaged: 0m, takenIn: 0m, sentBack: 4m, writtenOff: 0m, stillOpen: 0m);
        Assert.Equal((TransferDifferenceActions.Returned, TransferDifferenceActions.Received), (row.Recorded.Action, row.Last!.Action));
    }

    [Fact]
    public void Extra_goods_and_a_wrong_item_are_rows_of_their_own_with_no_quantities()
    {
        var wrong = Guid.NewGuid();
        var surplus = new Transfer(5m).Receive(1, good: 5m, extra: 2m).Report();
        var swapped = new Transfer(5m).ReceiveWithWrongItem(1, good: 2m, wrong, 3m);

        var extra = Assert.Single(surplus);
        Assert.Null(extra.Figures);
        Assert.Equal(1, extra.LineNo);
        Assert.Equal([TransferReasons.Extra], extra.Reasons);

        var report = swapped.Report();
        Assert.Equal(2, report.Count);
        var missing = Assert.Single(report, row => row.Figures is not null);
        Assert.Equal([TransferReasons.WrongGoods], missing.Reasons);
        var item = Assert.Single(report, row => row.Figures is null);
        Assert.Equal((wrong, null, "Came instead"), (item.ProductId, item.LineNo, item.Note));
        Assert.Equal([TransferReasons.WrongGoods], item.Reasons);
    }
}
