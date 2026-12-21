using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Http;

namespace ErpCore.Infrastructure.Export;

/// <summary>The two formats an export offers, as the query string names them.</summary>
public static class ExportFormats
{
    public const string Csv = "csv";

    public const string Xlsx = "xlsx";

    public static bool IsKnown(string format) => format is Csv or Xlsx;
}

/// <summary>The most rows one export may hold: a report or a list larger than this is narrowed by its filters, not downloaded.</summary>
public static class ExportLimits
{
    public const int Rows = 100_000;
}

/// <summary>
/// The one entry to the writers, for a report and for a list alike: it refuses an unknown format and a table at the row cap,
/// then picks the writer. The caller materialises the rows first, so no database connection is bound while the bytes are written or
/// while a slow client reads them, and writes its own audit row with <see cref="ExportFile.Format"/> and the row count.
/// </summary>
public static class ExportWriter
{
    public static readonly Error FormatInvalid = new("reporting.format_invalid", "An export format is csv or xlsx.");

    public static readonly Error TooLarge = new(
        "reporting.export_too_large",
        $"An export holds at most {ExportLimits.Rows} rows; narrow the filters.");

    /// <summary>
    /// Writes the table. A blank <paramref name="format"/> is CSV; <paramref name="csv"/> <c>excel-eu</c> selects the European CSV a local
    /// Excel expects (semicolons, comma decimals) and does not change an XLSX, whose numbers are typed cells. A
    /// <paramref name="rowCount"/> at or above <see cref="ExportLimits.Rows"/> is refused: the caller read at most that many rows, so
    /// reaching the cap means rows may be missing.
    /// </summary>
    public static Result<ExportFile> Write(ExportTable table, int rowCount, string? format, string? csv)
    {
        ArgumentNullException.ThrowIfNull(table);
        var chosen = string.IsNullOrWhiteSpace(format) ? ExportFormats.Csv : format;
        if (!ExportFormats.IsKnown(chosen))
        {
            return Result.Failure<ExportFile>(FormatInvalid);
        }

        if (rowCount >= ExportLimits.Rows)
        {
            return Result.Failure<ExportFile>(TooLarge);
        }

        return Result.Success(chosen == ExportFormats.Xlsx
            ? XlsxWriter.Write(table)
            : CsvWriter.Write(table, string.Equals(csv, "excel-eu", StringComparison.Ordinal)));
    }

    /// <summary>The RFC 7807 answer to a refused export: too many rows is 413, an unknown format 400.</summary>
    public static IResult Problem(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return Results.Problem(
            title: error.Message,
            statusCode: error.Code == TooLarge.Code ? StatusCodes.Status413PayloadTooLarge : StatusCodes.Status400BadRequest,
            extensions: new Dictionary<string, object?> { ["code"] = error.Code });
    }

    /// <summary>The download itself.</summary>
    public static IResult File(ExportFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return Results.File(file.Content, file.ContentType, file.FileName);
    }
}
