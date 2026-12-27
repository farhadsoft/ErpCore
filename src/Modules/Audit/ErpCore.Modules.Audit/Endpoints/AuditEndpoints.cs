using System.Text.Json;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Export;
using ErpCore.Infrastructure.HeavyReads;
using ErpCore.Modules.Audit.Application;
using ErpCore.Modules.Audit.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Audit.Endpoints;

/// <summary>The audit trail of the current company, newest first.</summary>
internal static class AuditEndpoints
{
    private const int DefaultTake = 50;

    private const int MaxTake = 100;

    private const string ListDescription =
        "The current company's audit trail, newest first (occurred_at, then id). Filters, all optional: entityType, entityId, userId "
        + "(GUID), action (Created, Updated, Deleted or an event name such as export), from (inclusive) and to (exclusive) as ISO 8601. "
        + "take is 1 to 100 (default 50); pass nextCursor back as cursor for the next page. Response: { items: [{ id, entityType, "
        + "entityId, action, changes: [{ field, old, new }], userId, occurredAt, correlationId }], nextCursor }. old and new are strings "
        + "or null: a created row has no old, a deleted row no new; an event row lists its details as new values. 400 with code "
        + "audit.filter_invalid or audit.cursor_invalid.";

    private const string ExportDescription =
        "The same rows and filters as GET /api/audit/entries (no cursor: the whole filtered range, newest first), as format csv "
        + "(default) or xlsx; csv=excel-eu writes the European CSV. Columns: Occurred at, Entity type, Entity id, Action, User id, "
        + "Changes (the JSON array of { field, old, new }; in xlsx cut at 32767 characters with a marker), Correlation id, Id. Needs audit.entries.read only. At most 100000 rows "
        + "(413 reporting.export_too_large). The download itself is recorded as an audit.entries / export row.";

    /// <summary>The most characters an Excel cell holds.</summary>
    internal const int XlsxCellLimit = 32_767;

    /// <summary>The entity type of the row an export of the trail writes about itself.</summary>
    public const string ExportList = "audit.entries";

    public static RouteGroupBuilder MapAudit(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        group.MapGet("/entries", ListAsync)
            .RequirePermission(AuditPermissions.EntriesRead)
            .WithDescription(ListDescription);
        group.MapGet("/entries/export", ExportAsync)
            .HeavyRead()
            .RequirePermission(AuditPermissions.EntriesRead)
            .WithSummary("Downloads the filtered audit trail as CSV or XLSX")
            .WithDescription(ExportDescription);
        return group;
    }

    private static async Task<IResult> ListAsync(
        [FromServices] IAuditQuery audit,
        string? entityType,
        string? entityId,
        string? userId,
        string? action,
        string? from,
        string? to,
        string? cursor,
        int? take,
        CancellationToken cancellationToken)
    {
        var filter = AuditWire.Filter(entityType, entityId, userId, action, from, to);
        if (filter.Error is { } filterError)
        {
            return AuditWire.Problem(filterError);
        }

        var after = AuditWire.Decode(cursor);
        if (after.Error is { } cursorError)
        {
            return AuditWire.Problem(cursorError);
        }

        var limit = Math.Clamp(take ?? DefaultTake, 1, MaxTake);
        var page = await audit.ListAsync(filter.Value, after.Value, limit, cancellationToken);

        return Results.Ok(new
        {
            items = page.Items.Select(AuditWire.Entry),
            nextCursor = page.Next is { } next ? AuditWire.Encode(next) : null,
        });
    }

    private static async Task<IResult> ExportAsync(
        [FromServices] IAuditQuery audit,
        [FromServices] IAuditTrail trail,
        string? entityType,
        string? entityId,
        string? userId,
        string? action,
        string? from,
        string? to,
        string? format,
        string? csv,
        CancellationToken cancellationToken)
    {
        var filter = AuditWire.Filter(entityType, entityId, userId, action, from, to);
        if (filter.Error is { } filterError)
        {
            return AuditWire.Problem(filterError);
        }

        var xlsx = string.Equals(format, ExportFormats.Xlsx, StringComparison.Ordinal);

        // One row past the cap is read so a range that does not fit is refused rather than cut short.
        var page = await audit.ListAsync(filter.Value, after: null, ExportLimits.Rows, cancellationToken);
        var rowCount = page.Items.Count + (page.Next is null ? 0 : 1);
        var table = new ExportTable(
            "Audit trail",
            "audit-trail",
            [
                new ExportColumn("Occurred at", ExportCellKind.Date),
                new ExportColumn("Entity type", ExportCellKind.Text),
                new ExportColumn("Entity id", ExportCellKind.Text),
                new ExportColumn("Action", ExportCellKind.Text),
                new ExportColumn("User id", ExportCellKind.Text),
                new ExportColumn("Changes", ExportCellKind.Text),
                new ExportColumn("Correlation id", ExportCellKind.Text),
                new ExportColumn("Id", ExportCellKind.Text),
            ],
            [
                .. page.Items.Select(entry => (IReadOnlyList<ExportCell>)
                [
                    ExportCell.Instant(entry.OccurredAt),
                    ExportCell.Of(entry.EntityType),
                    ExportCell.Of(entry.EntityId),
                    ExportCell.Of(entry.Action),
                    ExportCell.Of(entry.UserId),
                    ExportCell.Of(ChangesCell(entry.Changes, xlsx)),
                    ExportCell.Of(entry.CorrelationId ?? string.Empty),
                    ExportCell.Of(entry.Id),
                ]),
            ],
            null);

        var applied = filter.Value;
        return await ListExport.FileAsync(
            ExportList,
            table,
            rowCount,
            format,
            csv,
            new { entityType = applied.EntityType, entityId = applied.EntityId, userId = applied.UserId, action = applied.Action, from = applied.From, to = applied.To },
            trail.RecordAsync,
            cancellationToken);
    }

    /// <summary>
    /// The changes as the JSON array the list returns, with letters such as ə and ş written as they are rather than escaped. An Excel
    /// cell holds at most <see cref="XlsxCellLimit"/> characters, so in an XLSX a longer array is cut with a marker that says so; the
    /// CSV keeps it whole. The XLSX text is guarded here, before it is measured: the guard adds apostrophes, and the writer, which
    /// guards again (a no-op on guarded text), would otherwise cut the marker off or cut a text that was just under the limit with no
    /// marker at all.
    /// </summary>
    internal static string ChangesCell(IReadOnlyList<AuditChangeView> changes, bool xlsx)
    {
        var text = JsonSerializer.Serialize(changes.Select(change => new { field = change.Field, old = change.Old, @new = change.New }), AuditChangesReader.Readable);
        if (!xlsx)
        {
            return text;
        }

        text = CellSanitizer.Text(text);
        if (text.Length <= XlsxCellLimit)
        {
            return text;
        }

        var marker = $" … [cut: {text.Length} characters; the CSV export has them all]";
        return string.Concat(text.AsSpan(0, XlsxCellLimit - marker.Length), marker);
    }
}
