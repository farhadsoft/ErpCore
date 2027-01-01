namespace ErpCore.Infrastructure.Import;

/// <summary>What a cell of an uploaded file held. A CSV cell is always <see cref="Text"/>.</summary>
public enum ImportCellKind
{
    Text,
    Number,
    Date,
    Boolean,

    /// <summary>A formula: its text is never read, because what it shows is not what the file holds.</summary>
    Formula,

    /// <summary>An error value such as <c>#N/A</c>.</summary>
    Error,
}

/// <summary>
/// One cell as text, trimmed: a number with a decimal point and no exponent, a date as <c>yyyy-MM-dd</c>, a boolean as <c>true</c> or
/// <c>false</c>, nothing for a formula or an error.
/// </summary>
public readonly record struct ImportCell(ImportCellKind Kind, string Text)
{
    public static ImportCell Empty { get; } = new(ImportCellKind.Text, string.Empty);

    public bool IsEmpty => Kind == ImportCellKind.Text && Text.Length == 0;
}

/// <summary>One row of the file: its number as the spreadsheet shows it, and its cells by column, from the first one.</summary>
public sealed record ImportRow(int Number, IReadOnlyList<ImportCell> Cells)
{
    public ImportCell this[int column] => column < Cells.Count ? Cells[column] : ImportCell.Empty;
}

/// <summary>An uploaded table: its header and the rows below it; rows with nothing in them are left out.</summary>
public sealed record ImportSheet(IReadOnlyList<ImportCell> Header, IReadOnlyList<ImportRow> Rows)
{
    /// <summary>The number of the row the header is in.</summary>
    public int HeaderRow { get; init; } = 1;

    /// <summary>The first rows of the file, empty ones included, for a person who picks the header; none where it cannot be picked.</summary>
    public IReadOnlyList<ImportRow> FirstRows { get; init; } = [];

    /// <summary>Every total row that was found, and in <see cref="LeftOut"/> those that are not in <see cref="Rows"/>.</summary>
    public IReadOnlyList<ImportTotalRow> Totals { get; init; } = [];

    public IReadOnlyList<ImportTotalRow> LeftOut { get; init; } = [];
}

/// <summary>The bounds of an uploaded table. A file over any of them is refused as a whole.</summary>
public sealed record ImportLimits(int Rows, int Columns, int CellLength, int ZipEntries, long UnpackedBytes);

/// <summary>The two formats an import reads, by the content type of the request.</summary>
public static class ImportFormats
{
    public const string CsvContentType = "text/csv";

    public const string XlsxContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
}
