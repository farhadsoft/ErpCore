namespace ErpCore.Modules.Inventory.Application.OpeningFile;

/// <summary>What a load does with a row.</summary>
internal static class OpeningOutcomes
{
    /// <summary>Posted by the load.</summary>
    public const string New = "new";

    /// <summary>Loaded before with the same figures: skipped.</summary>
    public const string Existing = "existing";

    /// <summary>Nothing in stock: skipped. Exports of other systems are full of these.</summary>
    public const string Empty = "empty";

    /// <summary>Not right; one such row refuses the whole file.</summary>
    public const string Invalid = "invalid";
}

/// <summary>What a live opening document, one that is not cancelled, holds of one product in one warehouse.</summary>
internal sealed record LiveOpening(Guid DocumentId, string? Number, decimal Quantity, decimal UnitCost);

/// <summary>
/// The company's stock as an opening file sees it: the live openings, and the pairs with any movement besides those. A cancelled opening
/// and its reversal are in neither.
/// </summary>
internal sealed class OpeningStockState(
    IReadOnlyDictionary<(Guid Warehouse, Guid Product), LiveOpening> openings,
    IReadOnlySet<(Guid Warehouse, Guid Product)> moved)
{
    /// <summary>The documents that cannot be cancelled any more: one moved product is enough.</summary>
    private readonly HashSet<Guid> _locked =
        [.. openings.Where(opening => moved.Contains(opening.Key)).Select(opening => opening.Value.DocumentId)];

    public LiveOpening? OpeningOf((Guid Warehouse, Guid Product) pair) => openings.GetValueOrDefault(pair);

    public bool HasMoved((Guid Warehouse, Guid Product) pair) => moved.Contains(pair);

    public bool IsLocked(LiveOpening opening) => _locked.Contains(opening.DocumentId);
}

/// <summary>A row with its outcome; <c>Existing</c> is the document that holds it already.</summary>
internal sealed record OpeningCheckedRow(OpeningFileRow Row, string Outcome, LiveOpening? Existing, IReadOnlyList<OpeningRowError> Errors);

/// <summary>Decides what a load does with each row; the first rule that fits wins.</summary>
internal static class OpeningFileCheck
{
    public static IReadOnlyList<OpeningCheckedRow> Run(IReadOnlyList<OpeningFileRow> rows, OpeningStockState state)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(state);
        return [.. rows.Select(row => Check(row, state))];
    }

    private static OpeningCheckedRow Check(OpeningFileRow row, OpeningStockState state)
    {
        if (row.Errors.Count > 0)
        {
            return new OpeningCheckedRow(row, OpeningOutcomes.Invalid, null, row.Errors);
        }

        if (state.OpeningOf(row.Pair) is { } opening)
        {
            // Moved since or not: what the file says is what was loaded.
            if (opening.Quantity == row.Quantity && opening.UnitCost == row.UnitCost)
            {
                return new OpeningCheckedRow(row, OpeningOutcomes.Existing, opening, []);
            }

            return Invalid(row, state.IsLocked(opening)
                ? new OpeningRowError(
                    null,
                    null,
                    "inventory.opening_row_locked",
                    $"Document {opening.Number} holds this product with another quantity or cost, and it cannot be cancelled because a product in it has moved. Correct a quantity with a stock count; for a wrong cost ask the accountant.",
                    DocumentId: opening.DocumentId,
                    DocumentNumber: opening.Number)
                : new OpeningRowError(
                    null,
                    null,
                    "inventory.opening_row_differs",
                    $"Document {opening.Number} holds this product with another quantity or cost. Cancel that document, then load the file again.",
                    DocumentId: opening.DocumentId,
                    DocumentNumber: opening.Number));
        }

        if (row.Quantity == 0)
        {
            return new OpeningCheckedRow(row, OpeningOutcomes.Empty, null, []);
        }

        if (state.HasMoved(row.Pair))
        {
            return Invalid(row, new OpeningRowError(
                null, null, "inventory.opening_row_moved", "The product already has stock movements in this warehouse."));
        }

        return row.UnitCost > 0
            ? new OpeningCheckedRow(row, OpeningOutcomes.New, null, [])
            : Invalid(row, new OpeningRowError(
                OpeningFileReader.UnitCost, null, "inventory.opening_row_cost", "Opening stock needs a unit cost greater than zero."));
    }

    private static OpeningCheckedRow Invalid(OpeningFileRow row, OpeningRowError error) => new(row, OpeningOutcomes.Invalid, null, [error]);
}
