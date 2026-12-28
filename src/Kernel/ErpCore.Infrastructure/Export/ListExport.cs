using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace ErpCore.Infrastructure.Export;

/// <summary>
/// A list's download: the same writers, injection guard, BOM and row cap as a report export, and one audit row per file. The
/// route lives in the module that owns the list and needs the list's own read permission plus <c>reporting.export</c>; the module passes
/// its audit trail's <c>RecordAsync</c>, since the kernel references no module.
/// </summary>
public static class ListExport
{
    /// <summary>The audit action every export writes; the entity type is the list, for example <c>inventory.movements</c>.</summary>
    public const string AuditAction = "export";

    /// <summary>
    /// Writes the file, then the audit row: <paramref name="list"/> as the entity type, and the format, the row count and the
    /// <paramref name="filters"/> as details. Filters carry ids, dates and codes only, never a name, an address or an amount. A refused
    /// export (unknown format, too many rows) writes no audit row.
    /// </summary>
    public static async Task<IResult> FileAsync(
        string list,
        ExportTable table,
        int rowCount,
        string? format,
        string? csv,
        object filters,
        Func<string, string, string, CancellationToken, Task> audit,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(list);
        ArgumentNullException.ThrowIfNull(audit);
        var written = ExportWriter.Write(table, rowCount, format, csv);
        if (written.IsFailure)
        {
            return ExportWriter.Problem(written.Error!);
        }

        var file = written.Value;
        await audit(
            list,
            AuditAction,
            JsonSerializer.Serialize(new { format = file.Format, rowCount, filters }),
            cancellationToken);
        return ExportWriter.File(file);
    }

    /// <summary>
    /// <see cref="FileAsync"/> for a list too long to hold in memory (ERPCO-741): the same checks, file and audit row, with the rows
    /// taken in <paramref name="batches"/> and written one batch at a time into a temporary file, which is sent and then deleted.
    /// <paramref name="found"/> is how many rows the filters match: a refused export reads none of them. A list that cannot be counted
    /// without reading it gives null, and the download is refused while it is written, as soon as it reaches the row cap. No database
    /// connection is held while a slow client reads the file.
    /// </summary>
    public static async Task<IResult> RowsAsync(
        string list,
        string fileName,
        IReadOnlyList<ExportColumn> columns,
        int? found,
        IAsyncEnumerable<IReadOnlyList<IReadOnlyList<ExportCell>>> batches,
        string? format,
        string? csv,
        object filters,
        Func<string, string, string, CancellationToken, Task> audit,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(list);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(batches);
        ArgumentNullException.ThrowIfNull(audit);
        var chosen = string.IsNullOrWhiteSpace(format) ? ExportFormats.Csv : format;
        if (!ExportFormats.IsKnown(chosen))
        {
            return ExportWriter.Problem(ExportWriter.FormatInvalid);
        }

        if (found >= ExportLimits.Rows)
        {
            return ExportWriter.Problem(ExportWriter.TooLarge);
        }

        var file = TemporaryFile();
        try
        {
            var rowCount = 0;
            using (IRowWriter writer = chosen == ExportFormats.Xlsx
                ? new XlsxRowWriter(file, columns)
                : new CsvRowWriter(file, columns, string.Equals(csv, "excel-eu", StringComparison.Ordinal)))
            {
                await foreach (var batch in batches.WithCancellation(cancellationToken))
                {
                    rowCount += batch.Count;
                    if (rowCount >= ExportLimits.Rows)
                    {
                        break;
                    }

                    writer.Write(batch);
                }

                writer.Complete();
            }

            if (rowCount >= ExportLimits.Rows)
            {
                await file.DisposeAsync();
                return ExportWriter.Problem(ExportWriter.TooLarge);
            }

            await audit(list, AuditAction, JsonSerializer.Serialize(new { format = chosen, rowCount, filters }), cancellationToken);
            file.Position = 0;
        }
        catch
        {
            await file.DisposeAsync();
            throw;
        }

        return Results.File(
            file,
            chosen == ExportFormats.Xlsx ? XlsxWriter.ContentType : CsvWriter.ContentType,
            $"{fileName}.{chosen}");
    }

    /// <summary>
    /// Readable by the app's own user only, and gone when it is closed. Outside Windows its name is removed at once, so a killed
    /// process leaves no file with customer data behind.
    /// </summary>
    private static FileStream TemporaryFile()
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None,
            Options = FileOptions.DeleteOnClose,
            BufferSize = 64 * 1024,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        var path = Path.Combine(Path.GetTempPath(), "erpcore-export-" + Path.GetRandomFileName());
        var file = new FileStream(path, options);
        if (!OperatingSystem.IsWindows())
        {
            File.Delete(path);
        }

        return file;
    }

}
