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
}
