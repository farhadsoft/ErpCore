using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Application.OpeningFile;

/// <summary>Opening stock from a file: a check that writes nothing, and a load that posts all of it or nothing.</summary>
internal interface IOpeningStockImport
{
    Task<Result<OpeningFilePreview>> PreviewAsync(byte[] content, bool isCsv, DateOnly? asOf, CancellationToken cancellationToken);

    /// <summary>
    /// Reads and checks the file again, then posts one opening document per warehouse in one transaction. A file whose rows are all loaded
    /// already is a success that posts nothing.
    /// </summary>
    Task<Result<OpeningFileLoad>> ApplyAsync(
        byte[] content,
        bool isCsv,
        DateOnly? asOf,
        Guid? employeeId,
        CancellationToken cancellationToken);
}

/// <summary>How many rows have each outcome, and how many held more decimals than are stored.</summary>
internal sealed record OpeningFileCounts(int Total, int New, int Existing, int Empty, int Invalid, int Rounded)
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
            rows.Count(row => row.Row.IsRounded));
    }
}

internal sealed record OpeningFilePreview(DateOnly AsOf, Currency Currency, IReadOnlyList<OpeningCheckedRow> Rows)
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
