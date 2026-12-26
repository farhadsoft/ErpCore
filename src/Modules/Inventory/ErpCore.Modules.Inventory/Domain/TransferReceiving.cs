using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Domain;

/// <summary>What the receiving side entered: one entry per sent line, the items that were not sent, and a note.</summary>
internal sealed record TransferReceiptInput(
    IReadOnlyList<TransferReceiptLineInput> Lines,
    IReadOnlyList<TransferWrongItemInput> WrongItems,
    string? Note);

/// <summary>
/// What physically arrived of one sent line, by its number in the document. The damaged goods are taken in or sent back by which of
/// the two quantities they are entered in. <paramref name="Extra"/> is what came above what was still expected.
/// </summary>
internal sealed record TransferReceiptLineInput(
    int LineNo,
    decimal Good,
    decimal DamagedIn,
    decimal DamagedBack,
    decimal Extra,
    string? Reason,
    string? Note);

/// <summary>A product that arrived and was not on the line it came for.</summary>
internal sealed record TransferWrongItemInput(Guid ProductId, decimal Quantity, string? Note);

/// <summary>What the actions so far have done to one sent line.</summary>
internal readonly record struct SentLineProgress(decimal Closed, decimal GoingBack)
{
    public static SentLineProgress Of(IEnumerable<(string Outcome, decimal Quantity)> rows)
    {
        var closed = 0m;
        var goingBack = 0m;
        foreach (var (outcome, quantity) in rows)
        {
            if (TransferOutcomes.Closing.Contains(outcome, StringComparer.Ordinal))
            {
                closed += quantity;
            }

            if (outcome == TransferOutcomes.DamagedBack)
            {
                goingBack += quantity;
            }
            else if (outcome is TransferOutcomes.BackMarked or TransferOutcomes.LostGoingBack)
            {
                goingBack -= quantity;
            }
        }

        return new SentLineProgress(closed, goingBack);
    }
}

/// <summary>One sent line: the movement that took the goods out of the source, what it sent and at what cost, and how far it is.</summary>
internal sealed record SentLine(
    StockMovementId MovementId,
    Guid ProductId,
    decimal Quantity,
    decimal Cost,
    SentLineProgress Progress,
    Guid? StateId = null,
    Guid? CharacteristicId = null)
{
    /// <summary>Not yet closed, going back included: what is on the way.</summary>
    public decimal Open => Quantity - Progress.Closed;

    /// <summary>What the receiving side can still take or send back.</summary>
    public decimal Expected => Open - Progress.GoingBack;
}

/// <summary>One row a receipt writes. <paramref name="Line"/> is empty for a wrong item.</summary>
internal sealed record TransferOutcomeRow(
    SentLine? Line,
    Guid ProductId,
    string Outcome,
    decimal Quantity,
    decimal Cost,
    string? Reason,
    string? Note);

/// <summary>
/// Turns what the receiving side entered into the rows of a receipt, or refuses it. It knows nothing of the database: the caller
/// gives the sent lines of one document, as they are under its lock, so a line of any other document cannot be named.
/// </summary>
internal static class TransferReceiving
{
    /// <summary>The <c>note</c> columns.</summary>
    public const int NoteLength = 500;

    public static Result<IReadOnlyList<TransferOutcomeRow>> Plan(IReadOnlyList<SentLine> sent, TransferReceiptInput input)
    {
        if (Check(sent, input) is { } refused)
        {
            return Result.Failure<IReadOnlyList<TransferOutcomeRow>>(refused);
        }

        var rows = new List<TransferOutcomeRow>();
        foreach (var entry in input.Lines.OrderBy(line => line.LineNo))
        {
            var line = sent[entry.LineNo - 1];
            var note = Clean(entry.Note);
            var closed = line.Progress.Closed;

            // Good first, then damaged taken in: each takes its part of the sent cost by the running total.
            void Take(string outcome, decimal quantity, string? reason)
            {
                if (quantity == 0m)
                {
                    return;
                }

                var cost = StockCosting.ClosedCost(line.Cost, line.Quantity, closed + quantity)
                    - StockCosting.ClosedCost(line.Cost, line.Quantity, closed);
                closed += quantity;
                rows.Add(new TransferOutcomeRow(line, line.ProductId, outcome, quantity, cost, reason, note));
            }

            void Note(string outcome, decimal quantity, string reason)
            {
                if (quantity > 0m)
                {
                    rows.Add(new TransferOutcomeRow(line, line.ProductId, outcome, quantity, 0m, reason, note));
                }
            }

            Take(TransferOutcomes.Good, entry.Good, reason: null);
            Take(TransferOutcomes.DamagedIn, entry.DamagedIn, TransferReasons.Damaged);
            Note(TransferOutcomes.DamagedBack, entry.DamagedBack, TransferReasons.Damaged);
            Note(TransferOutcomes.Short, line.Expected - entry.Good - entry.DamagedIn - entry.DamagedBack, entry.Reason ?? TransferReasons.Short);
            Note(TransferOutcomes.Extra, entry.Extra, TransferReasons.Extra);
        }

        foreach (var item in input.WrongItems)
        {
            rows.Add(new TransferOutcomeRow(
                null, item.ProductId, TransferOutcomes.Extra, item.Quantity, 0m, TransferReasons.WrongGoods, Clean(item.Note)));
        }

        return rows.Count == 0
            ? Result.Failure<IReadOnlyList<TransferOutcomeRow>>(Invalid("Nothing is left to receive on this transfer.", "/lines"))
            : Result.Success<IReadOnlyList<TransferOutcomeRow>>(rows);
    }

    public static string? Clean(string? note) => string.IsNullOrWhiteSpace(note) ? null : note.Trim();

    private static Error? Check(IReadOnlyList<SentLine> sent, TransferReceiptInput input)
    {
        if (input.WrongItems.Count > StockLimits.Lines)
        {
            return StockLimits.TooManyLines();
        }

        if (NoteRefusal(input.Note, "/note") is { } inputNote)
        {
            return inputNote;
        }

        var named = new HashSet<int>();
        for (var index = 0; index < input.Lines.Count; index++)
        {
            var entry = input.Lines[index];
            var field = $"/lines/{index}";
            if (entry.LineNo < 1 || entry.LineNo > sent.Count)
            {
                return Invalid("The transfer has no line with that number.", $"{field}/lineNo");
            }

            if (!named.Add(entry.LineNo))
            {
                return Invalid("A line is entered once.", $"{field}/lineNo");
            }

            foreach (var (name, quantity) in new[]
                {
                    ("good", entry.Good), ("damagedIn", entry.DamagedIn), ("damagedBack", entry.DamagedBack), ("extra", entry.Extra),
                })
            {
                if (Quantity(quantity, $"{field}/{name}") is { } wrong)
                {
                    return wrong;
                }
            }

            if (entry.Reason is { } reason && reason is not (TransferReasons.Short or TransferReasons.WrongGoods))
            {
                return Invalid("The reason of a missing quantity is short or wrong_goods.", $"{field}/reason");
            }

            if (NoteRefusal(entry.Note, $"{field}/note") is { } entryNote)
            {
                return entryNote;
            }

            var line = sent[entry.LineNo - 1];
            var arrived = entry.Good + entry.DamagedIn + entry.DamagedBack;
            if (arrived > line.Expected)
            {
                return new Error(
                    "inventory.transfer_more_than_open",
                    "More is entered than is still on the way on this line; what came above it is entered as extra.",
                    new Dictionary<string, IReadOnlyList<string>> { [$"{field}/good"] = ["More than is still on the way."] });
            }

            if (entry.Extra > 0m && arrived != line.Expected)
            {
                return Invalid("Extra is what came above the quantity still on the way, so the line is received in full.", $"{field}/extra");
            }
        }

        if (named.Count != sent.Count)
        {
            return Invalid("Every line of the transfer is entered; a line where nothing arrived is entered as 0.", "/lines");
        }

        for (var index = 0; index < input.WrongItems.Count; index++)
        {
            var item = input.WrongItems[index];
            if (Quantity(item.Quantity, $"/wrongItems/{index}/quantity") is { } wrong)
            {
                return wrong;
            }

            if (item.Quantity == 0m)
            {
                return Invalid("A quantity is greater than zero.", $"/wrongItems/{index}/quantity");
            }

            if (NoteRefusal(item.Note, $"/wrongItems/{index}/note") is { } itemNote)
            {
                return itemNote;
            }
        }

        return null;
    }

    internal static Error? Quantity(decimal quantity, string field)
    {
        if (!StockLimits.InRange(quantity))
        {
            return StockLimits.OutOfRange(field);
        }

        if (quantity < 0m)
        {
            return Invalid("A quantity is not below zero.", field);
        }

        return StockCosting.Round(quantity, StockCosting.UnitDecimals) != quantity
            ? Invalid("A quantity has at most four decimal places.", field)
            : null;
    }

    /// <summary>A note a receipt cannot keep: too long, or with a control or invisible character. A receipt is never changed.</summary>
    internal static Error? NoteRefusal(string? note, string field) => Clean(note) switch
    {
        { Length: > NoteLength } => Invalid($"A note is at most {NoteLength} characters.", field),
        { } text when StockText.HasHidden(text) => Invalid("A note cannot hold control or invisible characters.", field),
        _ => null,
    };

    internal static Error Invalid(string message, string field) =>
        new("inventory.request_invalid", message, new Dictionary<string, IReadOnlyList<string>> { [field] = [message] });
}
