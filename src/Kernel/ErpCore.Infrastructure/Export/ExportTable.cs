namespace ErpCore.Infrastructure.Export;

/// <summary>What a cell holds, so a writer can type it: a number stays a number in Excel and a text cell stays text.</summary>
public enum ExportCellKind
{
    Text,
    Money,
    Quantity,
    Date,
}

public sealed record ExportColumn(string Header, ExportCellKind Kind);

/// <summary>
/// One cell: the text a CSV prints, or the number an Excel cell holds. <see cref="Text"/> is null only for a numeric cell; a text cell
/// is never re-interpreted as a formula. <see cref="Scale"/> is the decimals a numeric cell is written with; null is the kind's own
/// (money 2, quantity 4).
/// </summary>
public sealed record ExportCell(string? Text, decimal? Number, ExportCellKind Kind, int? Scale = null)
{
    public static ExportCell Of(string text) => new(text, null, ExportCellKind.Text);

    public static ExportCell Money(decimal amount, int? scale = null) => new(null, amount, ExportCellKind.Money, scale);

    public static ExportCell Quantity(decimal quantity, int? scale = null) => new(null, quantity, ExportCellKind.Quantity, scale);

    /// <summary>The decimals this cell is written with: its own scale, else the kind's (money 2, quantity 4).</summary>
    public int Decimals => Scale ?? (Kind == ExportCellKind.Money ? 2 : 4);

    public static ExportCell Date(DateOnly date) => new(date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), null, ExportCellKind.Date);

    /// <summary>An instant as UTC ISO 8601 (<c>2026-01-31T09:15:00Z</c>): one reading whatever the reader's time zone.</summary>
    public static ExportCell Instant(DateTimeOffset instant) =>
        new(instant.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture), null, ExportCellKind.Date);

    /// <summary>An id cell, empty when there is no id.</summary>
    public static ExportCell Of(Guid? id) => new(id?.ToString() ?? string.Empty, null, ExportCellKind.Text);
}

/// <summary>A report flattened for a file: the title, the columns, the rows, and the totals row a reader expects at the end.</summary>
public sealed record ExportTable(
    string Title,
    string FileName,
    IReadOnlyList<ExportColumn> Columns,
    IReadOnlyList<IReadOnlyList<ExportCell>> Rows,
    IReadOnlyList<ExportCell>? Totals);

/// <summary>The bytes of an export and what a browser saves them as.</summary>
public sealed record ExportFile(byte[] Content, string ContentType, string FileName, string Format);
