using System.Globalization;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Domain;

/// <summary>What the sending side confirms came back, or never left: a quantity per sent line, and a note.</summary>
internal sealed record TransferReturnInput(IReadOnlyList<TransferReturnLineInput> Lines, string? Note);

internal sealed record TransferReturnLineInput(int LineNo, decimal Quantity);

/// <summary>What is written off: per sent line what never arrived and what is going back, and a note.</summary>
internal sealed record TransferWriteOffInput(IReadOnlyList<TransferWriteOffLineInput> Lines, string? Note);

internal sealed record TransferWriteOffLineInput(int LineNo, decimal NeverArrived, decimal GoingBack);

/// <summary>
/// Turns what the sending side, or the Admin, entered into the rows of an action that closes what is on the way, or refuses it. It
/// knows nothing of the database: the caller gives the sent lines of one document, as they are under its lock, so a line of any other
/// document cannot be named. Every action may be partial, and closes only what is entered.
/// </summary>
internal static class TransferClosing
{
    private sealed record Part(string Field, string Outcome, decimal Quantity, decimal Limit);

    /// <summary>Goods the receiving side sent back and the sending warehouse has in hand again.</summary>
    public static Result<IReadOnlyList<TransferOutcomeRow>> ConfirmReturn(IReadOnlyList<SentLine> sent, TransferReturnInput input) =>
        Plan(
            sent,
            input.Note,
            [.. input.Lines.Select(line => line.LineNo)],
            (index, line) => [new Part($"/lines/{index}/quantity", TransferOutcomes.BackMarked, input.Lines[index].Quantity, line.Progress.GoingBack)]);

    /// <summary>Goods that never arrived, or never left, and go back into the sending warehouse.</summary>
    public static Result<IReadOnlyList<TransferOutcomeRow>> ReturnUnarrived(IReadOnlyList<SentLine> sent, TransferReturnInput input) =>
        Plan(
            sent,
            input.Note,
            [.. input.Lines.Select(line => line.LineNo)],
            (index, line) => [new Part($"/lines/{index}/quantity", TransferOutcomes.BackUnmarked, input.Lines[index].Quantity, line.Expected)]);

    /// <summary>Goods given up as lost. What never arrived is taken first, then what is going back.</summary>
    public static Result<IReadOnlyList<TransferOutcomeRow>> WriteOff(IReadOnlyList<SentLine> sent, TransferWriteOffInput input) =>
        Plan(
            sent,
            input.Note,
            [.. input.Lines.Select(line => line.LineNo)],
            (index, line) =>
            [
                new Part($"/lines/{index}/neverArrived", TransferOutcomes.LostOpen, input.Lines[index].NeverArrived, line.Expected),
                new Part($"/lines/{index}/goingBack", TransferOutcomes.LostGoingBack, input.Lines[index].GoingBack, line.Progress.GoingBack),
            ]);

    private static Result<IReadOnlyList<TransferOutcomeRow>> Plan(
        IReadOnlyList<SentLine> sent,
        string? note,
        IReadOnlyList<int> lineNumbers,
        Func<int, SentLine, IReadOnlyList<Part>> partsOf)
    {
        // Before the faults are gathered: there is one for every line of the request.
        if (lineNumbers.Count > StockLimits.Lines)
        {
            return Result.Failure<IReadOnlyList<TransferOutcomeRow>>(StockLimits.TooManyLines());
        }

        // Every fault at once, each under the line it is on (decision 174).
        var faults = new TransferFaults();
        faults.Add(TransferReceiving.NoteRefusal(note, "/note"));
        var named = new HashSet<int>();
        var rows = new List<(int LineNo, TransferOutcomeRow Row)>();
        for (var index = 0; index < lineNumbers.Count; index++)
        {
            var lineNo = lineNumbers[index];
            var field = $"/lines/{index}/lineNo";
            if (lineNo < 1 || lineNo > sent.Count)
            {
                faults.Add(TransferFaults.NoSuchLine(lineNo, sent.Count, field));
                continue;
            }

            var line = sent[lineNo - 1];
            var at = TransferFaults.At(lineNo, line);
            if (!named.Add(lineNo))
            {
                faults.Add(TransferReceiving.Invalid($"{at}: the line is entered twice; a line is entered once.", field));
                continue;
            }

            var closed = line.Progress.Closed;
            foreach (var part in partsOf(index, line))
            {
                if (TransferReceiving.Quantity(part.Quantity, part.Field) is { } wrong)
                {
                    faults.Add(wrong, at);
                    continue;
                }

                if (part.Quantity > part.Limit)
                {
                    faults.Add(TransferReceiving.MoreThanOpen(
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"{at}: {part.Quantity:0.####} is entered {Words(part.Outcome)}, only {part.Limit:0.####} can be."),
                        part.Field));
                    continue;
                }

                if (part.Quantity == 0m)
                {
                    continue;
                }

                // Its part of the sent cost by the running total, so the parts of a line add up to what it cost.
                var cost = StockCosting.ClosedCost(line.Cost, line.Quantity, closed + part.Quantity)
                    - StockCosting.ClosedCost(line.Cost, line.Quantity, closed);
                closed += part.Quantity;
                rows.Add((lineNo, new TransferOutcomeRow(line, line.ProductId, part.Outcome, part.Quantity, cost, Reason: null, Note: null)));
            }
        }

        if (faults.Refusal() is { } refused)
        {
            return Refused(refused);
        }

        return rows.Count == 0
            ? Refused(TransferReceiving.Invalid("Nothing is entered.", "/lines"))
            : Result.Success<IReadOnlyList<TransferOutcomeRow>>([.. rows.OrderBy(row => row.LineNo).Select(row => row.Row)]);
    }

    private static string Words(string outcome) => outcome switch
    {
        TransferOutcomes.BackMarked => "as returned",
        TransferOutcomes.BackUnmarked => "as never arrived",
        TransferOutcomes.LostOpen => "as lost before arriving",
        _ => "as lost on the way back",
    };

    private static Result<IReadOnlyList<TransferOutcomeRow>> Refused(Error error) =>
        Result.Failure<IReadOnlyList<TransferOutcomeRow>>(error);
}
