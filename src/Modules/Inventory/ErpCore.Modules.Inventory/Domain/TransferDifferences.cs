namespace ErpCore.Modules.Inventory.Domain;

/// <summary>What an action did to a line, as the report of differences names it.</summary>
internal static class TransferDifferenceActions
{
    public const string Received = "received";

    public const string ReturnConfirmed = "return_confirmed";

    public const string Returned = "returned";

    public const string WrittenOff = "written_off";
}

/// <summary>One action named in a row: what was done, the day and moment, and who did it.</summary>
internal sealed record TransferDifferenceAction(string Action, DateOnly Date, DateTimeOffset At, string By);

/// <summary>
/// The quantities of one sent line, and the cost of those that money moved for. Short and damaged are what the first receipt found;
/// the rest is what became of them. Always: <c>Short + Damaged = TakenIn + SentBack + WrittenOff + StillOpen</c>, both sides being
/// the sent quantity less the good goods of the first receipt. <paramref name="NeverArrived"/> is the part of
/// <paramref name="SentBack"/> that the sender took back without anyone sending it, and <paramref name="GoingBack"/> the part of
/// <paramref name="StillOpen"/> that the receiver sent back.
/// </summary>
internal sealed record TransferDifferenceFigures(
    decimal Short,
    decimal Damaged,
    decimal TakenIn,
    decimal SentBack,
    decimal NeverArrived,
    decimal WrittenOff,
    decimal StillOpen,
    decimal GoingBack,
    decimal TakenInCost,
    decimal SentBackCost,
    decimal WrittenOffCost,
    decimal StillOpenCost);

/// <summary>
/// One row of the report: a sent line with a difference, or goods noted as extra, which have no figures.
/// <paramref name="Recorded"/> is the action that first recorded the difference and <paramref name="Last"/> a later one that moved
/// something, if there is one.
/// </summary>
internal sealed record TransferDifference(
    Guid RowId,
    int? LineNo,
    Guid ProductId,
    IReadOnlyList<string> Reasons,
    string? Note,
    TransferDifferenceFigures? Figures,
    TransferDifferenceAction Recorded,
    TransferDifferenceAction? Last,
    DateOnly? WrittenOffOn);

/// <summary>
/// The rows of the report "transfer differences and losses" for one document (decision 57, transfer plan 3.11). It knows nothing of
/// the database: the caller gives the sent lines in their order, and every action of the document with its rows.
/// </summary>
internal static class TransferDifferences
{
    public static IReadOnlyList<TransferDifference> Of(
        IReadOnlyList<SentLine> sent,
        IReadOnlyList<StockTransferReceipt> receipts,
        IReadOnlyList<StockTransferReceiptLine> rows)
    {
        var actions = receipts.OrderBy(receipt => receipt.RecordedAt).ThenBy(receipt => receipt.Id.Value).ToList();
        var byReceipt = rows.ToLookup(row => row.ReceiptId);
        var found = new List<TransferDifference>();
        var lineNumbers = new Dictionary<StockMovementId, int>();

        for (var index = 0; index < sent.Count; index++)
        {
            var line = sent[index];
            lineNumbers[line.MovementId] = index + 1;
            var done = actions
                .Select(receipt => (Receipt: receipt, Rows: byReceipt[receipt.Id].Where(row => row.SentMovementId == line.MovementId).ToList()))
                .Where(action => action.Rows.Count > 0)
                .ToList();
            if (OfLine(line, index + 1, done) is { } difference)
            {
                found.Add(difference);
            }
        }

        // Goods above what was sent, and wrong items, never became stock: a note, with no quantities of the line.
        foreach (var receipt in actions)
        {
            found.AddRange(byReceipt[receipt.Id]
                .Where(row => row.Outcome == TransferOutcomes.Extra)
                .Select(row => new TransferDifference(
                    row.Id.Value,
                    row.SentMovementId is { } movement ? lineNumbers[movement] : null,
                    row.ProductId,
                    [row.Reason ?? TransferReasons.Extra],
                    row.Note,
                    Figures: null,
                    Action(receipt, [row]),
                    Last: null,
                    WrittenOffOn: null)));
        }

        return found;
    }

    private static TransferDifference? OfLine(
        SentLine line, int lineNo, List<(StockTransferReceipt Receipt, List<StockTransferReceiptLine> Rows)> done)
    {
        var all = done.SelectMany(action => action.Rows).ToList();
        var first = done.FindIndex(action => action.Receipt.Kind == TransferReceiptKinds.Received);
        List<StockTransferReceiptLine> atFirst = first < 0 ? [] : done[first].Rows;
        var later = done.Where((action, index) => index > first && first >= 0 && action.Receipt.Kind == TransferReceiptKinds.Received)
            .SelectMany(action => action.Rows)
            .ToList();

        var damaged = Sum(atFirst, TransferOutcomes.DamagedIn, TransferOutcomes.DamagedBack);
        var missing = first < 0 ? line.Quantity : line.Quantity - Sum(atFirst, TransferOutcomes.Good) - damaged;
        var sentBack = Sum(all, TransferOutcomes.BackMarked, TransferOutcomes.BackUnmarked);
        var writtenOff = Sum(all, TransferOutcomes.LostOpen, TransferOutcomes.LostGoingBack);

        // With no receipt yet a line that is only on the way is not a difference: somebody has to have taken some back or written it off.
        var differs = first < 0 ? sentBack > 0m || writtenOff > 0m : missing > 0m || damaged > 0m;
        if (!differs)
        {
            return null;
        }

        var progress = SentLineProgress.Of(all.Select(row => (row.Outcome, row.Quantity)));
        var takenIn = Sum(atFirst, TransferOutcomes.DamagedIn) + Sum(later, TransferOutcomes.Good, TransferOutcomes.DamagedIn);
        var takenInCost = Cost(atFirst, TransferOutcomes.DamagedIn) + Cost(later, TransferOutcomes.Good, TransferOutcomes.DamagedIn);
        var closedCost = all.Where(row => TransferOutcomes.Closing.Contains(row.Outcome, StringComparer.Ordinal)).Sum(row => row.Cost);

        var reasons = new List<string>();
        if (missing > 0m)
        {
            reasons.Add(atFirst.FirstOrDefault(row => row.Outcome == TransferOutcomes.Short)?.Reason ?? TransferReasons.Short);
        }

        if (damaged > 0m)
        {
            reasons.Add(TransferReasons.Damaged);
        }

        // The first action that recorded the difference: a receipt that found all in order recorded none.
        var recorded = done.FindIndex(action => action.Receipt.Kind != TransferReceiptKinds.Received
            || action.Rows.Any(row => row.Outcome is TransferOutcomes.Short or TransferOutcomes.DamagedIn or TransferOutcomes.DamagedBack));
        var last = done.FindLastIndex(action => action.Rows.Any(row => row.Outcome is not (TransferOutcomes.Short or TransferOutcomes.Extra)));
        var writtenOffOn = done.Where(action => action.Receipt.Kind == TransferReceiptKinds.WrittenOff)
            .Select(action => (DateOnly?)action.Receipt.ReceiptDate)
            .LastOrDefault();

        return new TransferDifference(
            line.MovementId.Value,
            lineNo,
            line.ProductId,
            reasons,
            atFirst.Select(row => row.Note).FirstOrDefault(note => note is not null),
            new TransferDifferenceFigures(
                missing,
                damaged,
                takenIn,
                sentBack,
                Sum(all, TransferOutcomes.BackUnmarked),
                writtenOff,
                line.Quantity - progress.Closed,
                progress.GoingBack,
                takenInCost,
                Cost(all, TransferOutcomes.BackMarked, TransferOutcomes.BackUnmarked),
                Cost(all, TransferOutcomes.LostOpen, TransferOutcomes.LostGoingBack),
                line.Cost - closedCost),
            Action(done[recorded].Receipt, done[recorded].Rows),
            last > recorded ? Action(done[last].Receipt, done[last].Rows) : null,
            writtenOffOn);
    }

    private static TransferDifferenceAction Action(StockTransferReceipt receipt, List<StockTransferReceiptLine> rows) =>
        new(
            receipt.Kind switch
            {
                TransferReceiptKinds.Received => TransferDifferenceActions.Received,
                TransferReceiptKinds.WrittenOff => TransferDifferenceActions.WrittenOff,
                _ => rows.Any(row => row.Outcome == TransferOutcomes.BackMarked)
                    ? TransferDifferenceActions.ReturnConfirmed
                    : TransferDifferenceActions.Returned,
            },
            receipt.ReceiptDate,
            receipt.RecordedAt,
            receipt.EmployeeName);

    private static decimal Sum(List<StockTransferReceiptLine> rows, params ReadOnlySpan<string> outcomes)
    {
        var total = 0m;
        foreach (var row in rows)
        {
            if (outcomes.Contains(row.Outcome))
            {
                total += row.Quantity;
            }
        }

        return total;
    }

    private static decimal Cost(List<StockTransferReceiptLine> rows, params ReadOnlySpan<string> outcomes)
    {
        var total = 0m;
        foreach (var row in rows)
        {
            if (outcomes.Contains(row.Outcome))
            {
                total += row.Cost;
            }
        }

        return total;
    }
}
