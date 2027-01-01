using ErpCore.Infrastructure.Import;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Application.OpeningFile;

/// <summary>Opening stock from a file: a check that writes nothing, and a load that posts all of it or nothing.</summary>
internal interface IOpeningStockImport
{
    /// <summary>Whether the company names a characteristic's value on stock, so the file has a column for it.</summary>
    Task<bool> UsesCharacteristicsAsync(CancellationToken cancellationToken);

    Task<Result<OpeningFilePreview>> PreviewAsync(
        byte[] content, bool isCsv, DateOnly? asOf, OpeningFileChoice choice, CancellationToken cancellationToken);

    /// <summary>The columns of a file and what each would be; nothing is saved.</summary>
    Task<Result<ImportLook>> LookAsync(byte[] content, bool isCsv, string? language, ImportChoice choice, CancellationToken cancellationToken);

    /// <summary>
    /// Reads and checks the file again, then posts one opening document per warehouse in one transaction. A file with nothing the book is
    /// missing is a success that posts nothing.
    /// </summary>
    Task<Result<OpeningFileLoad>> ApplyAsync(
        byte[] content,
        bool isCsv,
        DateOnly? asOf,
        Guid? employeeId,
        OpeningFileChoice choice,
        CancellationToken cancellationToken);
}

/// <summary>What the person said about a file: which column is what, and the warehouse all of it is about when no column says so.</summary>
internal sealed record OpeningFileChoice(ImportChoice Columns, Guid? WarehouseId);

/// <summary>How many rows have each outcome, and how many held more decimals than are stored.</summary>
internal sealed record OpeningFileCounts(int Total, int New, int Existing, int Empty, int Invalid, int Rounded, int NotBooked)
{
    public static OpeningFileCounts Of(IReadOnlyList<OpeningCheckedRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        int Count(string outcome) => rows.Count(row => row.Outcome == outcome);
        return new(
            rows.Count,
            Count(OpeningOutcomes.New),
            Count(OpeningOutcomes.Existing),
            Count(OpeningOutcomes.Empty),
            Count(OpeningOutcomes.Invalid),
            rows.Count(row => row.Row.IsRounded),
            rows.Count(row => OpeningOutcomes.IsNotBooked(row.Outcome)));
    }
}

/// <summary>A product a warehouse of the file holds in the book at the date, and the file does not name for it.</summary>
internal sealed record OpeningUnnamed(
    string WarehouseCode, string? ProductCode, string? ProductName, decimal Quantity, string? Characteristic = null);

/// <summary>
/// <c>NotInFile</c> is the first of those; <c>NotInFileCount</c> is how many there are. <c>HeaderRow</c> is the row the column names were read
/// from, and <c>Totals</c> are the total rows that were left out. <c>Remembered</c> says that a column was read as the company chose it
/// for an earlier file.
/// </summary>
internal sealed record OpeningFilePreview(
    DateOnly AsOf,
    Currency Currency,
    IReadOnlyList<OpeningCheckedRow> Rows,
    IReadOnlyList<OpeningUnnamed> NotInFile,
    int NotInFileCount,
    int HeaderRow,
    IReadOnlyList<ImportTotalRow> Totals,
    bool Remembered)
{
    public OpeningFileCounts Counts => OpeningFileCounts.Of(Rows);
}

/// <summary>One document a load posted.</summary>
internal sealed record OpeningFileDocument(Guid Id, string Number, Guid WarehouseId, string WarehouseCode, int LineCount, decimal TotalCost);

/// <summary>What a load did: the short answer that is also stored for a repeat of its key.</summary>
internal sealed record OpeningFileLoad(
    DateOnly AsOf,
    Currency Currency,
    OpeningFileCounts Counts,
    IReadOnlyList<OpeningFileDocument> Documents);
