using ErpCore.Modules.Inventory.Domain;

namespace ErpCore.Modules.Inventory.Application.OpeningFile;

/// <summary>What a load does with a row. The file means the start of its date, and only what the book is missing is booked.</summary>
internal static class OpeningOutcomes
{
    /// <summary>Posted by the load: what the file has more than the book.</summary>
    public const string New = "new";

    /// <summary>The book holds the file's quantity already: skipped.</summary>
    public const string Existing = "existing";

    /// <summary>Nothing in the file and nothing in the book: skipped. Exports of other systems are full of these.</summary>
    public const string Empty = "empty";

    /// <summary>Not right; one such row refuses the whole file.</summary>
    public const string Invalid = "invalid";

    // The rows below are not booked and are listed; the other rows load.

    /// <summary>Pieces sent here before the date were not taken in before it: receive them, then count.</summary>
    public const string NotReceived = "not_received";

    /// <summary>The book holds more than the file, pieces against a zero included: count it.</summary>
    public const string More = "more";

    /// <summary>The book at the date, or the stock today, is below zero: count it.</summary>
    public const string BelowZero = "below_zero";

    /// <summary>Counted on or after the date, so the count is the newer word: count it.</summary>
    public const string Counted = "counted";

    /// <summary>The product has opening stock of a later date: count it.</summary>
    public const string LaterOpening = "later_opening";

    /// <summary>The book holds pieces without a cost: ask the accountant.</summary>
    public const string NoCost = "no_cost";

    /// <summary>
    /// The row names a value and the book holds pieces of the product without one. They may be the same pieces, so adding the row
    /// could book them twice: count them first.
    /// </summary>
    public const string NoValue = "no_value";

    public static bool IsNotBooked(string outcome) =>
        outcome is NotReceived or More or BelowZero or Counted or LaterOpening or NoCost or NoValue;
}

/// <summary>A live opening document, one that is not cancelled, that holds a product in a warehouse.</summary>
internal sealed record LiveOpening(Guid DocumentId, string? Number, DateOnly Date, decimal UnitCost);

/// <summary>
/// One product in one warehouse, or one value of it, as a file of one date sees it. <c>Quantity</c> is the book: the movements dated
/// before that date and every live opening, whatever its date. <c>MovedSince</c> is the rest, so the two add up to the stock today.
/// The cost is kept per product and warehouse, so <c>Cost</c> is that of every value together, and <c>LastMovement</c> and
/// <c>IsCounted</c> are the product's too. <c>Opening</c> and <c>HasLaterOpening</c> are about the row's value.
/// </summary>
internal sealed record OpeningBook(
    decimal Quantity,
    decimal Cost,
    decimal MovedSince,
    DateOnly? LastMovement,
    LiveOpening? Opening,
    bool HasLaterOpening,
    bool IsCounted,
    bool IsNotReceived)
{
    public static OpeningBook Nothing { get; } = new(0m, 0m, 0m, null, null, false, false, false);

    /// <summary>The pieces <c>Cost</c> is the cost of: the product's in the warehouse, of every value.</summary>
    public decimal ProductQuantity { get; init; }

    /// <summary>The latest live opening of the product in the warehouse whose pieces have no value.</summary>
    public LiveOpening? OpeningWithoutValue { get; init; }

    /// <summary>The row names a value and the book holds pieces of the product without one.</summary>
    public bool HasNoValue { get; init; }

    /// <summary>The book holds pieces of the product without a value, whether or not the row names one.</summary>
    public bool HoldsWithoutValue { get; init; }

    /// <summary>Pieces of the product without a value were sent here and not taken in, whether or not the row names one.</summary>
    public bool ExpectsWithoutValue { get; init; }

    public decimal Today => Quantity + MovedSince;

    /// <summary>The book of a value the product does not have yet: no pieces of its own, and what is true of every value.</summary>
    public OpeningBook OfNewValue() =>
        this with
        {
            Quantity = 0m,
            MovedSince = 0m,
            Opening = null,
            HasLaterOpening = false,
            HasNoValue = HoldsWithoutValue,
            IsNotReceived = ExpectsWithoutValue,
        };
}

/// <summary>The books of the file's rows, by warehouse, product and value; a key that is not here has nothing.</summary>
internal sealed class OpeningStockState(IReadOnlyDictionary<(Guid Warehouse, Guid Product, Guid? Characteristic), OpeningBook> books)
{
    public OpeningBook BookOf((Guid Warehouse, Guid Product, Guid? Characteristic) key) =>
        books.GetValueOrDefault(key) ?? OpeningBook.Nothing;
}

/// <summary>
/// A row with its outcome and the book it was decided against, which a row that is wrong by itself has none of.
/// </summary>
internal sealed record OpeningCheckedRow(OpeningFileRow Row, string Outcome, OpeningBook Book, IReadOnlyList<OpeningRowError> Errors)
{
    /// <summary>What the load adds: the file less the book, and nothing for a row it does not book.</summary>
    public decimal Added => Outcome == OpeningOutcomes.New ? Row.Quantity - Book.Quantity : 0m;

    public decimal AddedCost => StockCosting.Round(Added * Row.UnitCost, StockCosting.TotalDecimals);

    /// <summary>The load makes this row's value: it adds the row, and the product does not have the value yet.</summary>
    public bool CreatesCharacteristic => Outcome == OpeningOutcomes.New && Row.IsNewValue;

    /// <summary>The opening document that holds a row that is loaded already.</summary>
    public LiveOpening? Existing => Outcome == OpeningOutcomes.Existing ? Book.Opening : null;

    /// <summary>
    /// The opening a row that will be added has there already, of its own value or else of pieces without one, which may have been the
    /// row's. The same paper with a later date would book sold goods again, so the screen asks whether they were counted again. An
    /// opening of another value says nothing about this one.
    /// </summary>
    public LiveOpening? PriorOpening => Outcome == OpeningOutcomes.New ? Book.Opening ?? Book.OpeningWithoutValue : null;

    /// <summary>
    /// The file's cost is not the one the book was loaded with, or, for stock that came otherwise, not its average. Only said of a row
    /// whose quantity the book holds already.
    /// </summary>
    public bool CostDiffers =>
        Outcome == OpeningOutcomes.Existing
        && (Book.Opening?.UnitCost ?? Average(Book)) is { } loaded
        && Row.UnitCost != loaded;

    /// <summary>The product's average cost in the warehouse, or null when its pieces add up to none.</summary>
    private static decimal? Average(OpeningBook book) =>
        book.ProductQuantity == 0 ? null : StockCosting.Round(book.Cost / book.ProductQuantity, StockCosting.UnitDecimals);
}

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
        // A row whose warehouse or product is not known has no book yet: it is taken for one to add.
        var book = row.IsPlaced ? state.BookOf(row.Key) : OpeningBook.Nothing;
        if (row.Errors.Count > 0)
        {
            // Every fault of the row at once (decision 174), so a missing cost is said beside the others.
            return new OpeningCheckedRow(
                row, OpeningOutcomes.Invalid, OpeningBook.Nothing, LacksCostToo(row, book) ? [.. row.Errors, NoCostWritten(row)] : row.Errors);
        }

        var outcome = Outcome(row, book);
        return outcome == OpeningOutcomes.New && row.UnitCost <= 0
            ? new OpeningCheckedRow(row, OpeningOutcomes.Invalid, book, [NoCostWritten(row)])
            : new OpeningCheckedRow(row, outcome, book, []);
    }

    /// <summary>
    /// A row that is wrong already would be refused for its cost as well once the rest is put right. A cost cell with a fault of its own
    /// has said so, and a service is not loaded at whatever cost. A quantity that could not be read is taken for pieces to add, unless
    /// the book holds some.
    /// </summary>
    private static bool LacksCostToo(OpeningFileRow row, OpeningBook book)
    {
        if (row.UnitCost > 0
            || row.Errors.Any(error => error.Field == OpeningFileReader.UnitCost || error.Code == OpeningFileReader.ServiceCode))
        {
            return false;
        }

        // The pieces of the product's other values say nothing about the one the row will name, which may be new.
        var own = row.IsValueUnknown ? book.OfNewValue() : book;
        return row.Errors.Any(error => error.Field == OpeningFileReader.Quantity)
            ? own.Quantity == 0
            : Outcome(row, own) == OpeningOutcomes.New;
    }

    private static OpeningRowError NoCostWritten(OpeningFileRow row) =>
        new(OpeningFileReader.UnitCost, null, "inventory.opening_row_cost", "Opening stock needs a unit cost greater than zero.",
            Typed: row.TypedUnitCost);

    private static string Outcome(OpeningFileRow row, OpeningBook book)
    {
        if (book.IsNotReceived)
        {
            return OpeningOutcomes.NotReceived;
        }

        // A zero against pieces is here too, ahead of "empty".
        if (row.Quantity < book.Quantity)
        {
            return OpeningOutcomes.More;
        }

        if (book.Quantity < 0 || book.Today < 0)
        {
            return OpeningOutcomes.BelowZero;
        }

        if (row.Quantity == book.Quantity)
        {
            return row.Quantity == 0 ? OpeningOutcomes.Empty : OpeningOutcomes.Existing;
        }

        if (book.HasNoValue)
        {
            return OpeningOutcomes.NoValue;
        }

        if (book.IsCounted)
        {
            return OpeningOutcomes.Counted;
        }

        if (book.HasLaterOpening)
        {
            return OpeningOutcomes.LaterOpening;
        }

        return book.ProductQuantity > 0 && book.Cost <= 0 ? OpeningOutcomes.NoCost : OpeningOutcomes.New;
    }
}
