using ErpCore.Modules.Audit.Application;
using ErpCore.Modules.Audit.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Audit.Infrastructure;

internal sealed class AuditQuery(AuditDbContext db, AuditMasking masking) : IAuditQuery
{
    public async Task<AuditPage> ListAsync(AuditFilter filter, AuditCursor? after, int take, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);

        // The keyset is the row comparison (occurred_at, id) < (cursor), which the (tenant_id, occurred_at) index serves; Npgsql
        // translates it from EF.Functions.LessThan on two tuples, so no SQL is written by hand.
        var query = db.Entries.AsNoTracking();
        if (after is { } cursor)
        {
            var id = new AuditEntryId(cursor.Id);
            query = query.Where(entry => EF.Functions.LessThan(
                ValueTuple.Create(entry.OccurredAt, entry.Id),
                ValueTuple.Create(cursor.OccurredAt, id)));
        }

        var rows = await Filtered(query, filter)
            .OrderByDescending(entry => entry.OccurredAt)
            .ThenByDescending(entry => entry.Id)
            .Take(take + 1)
            .ToListAsync(cancellationToken);

        var page = await masking.ApplyAsync([.. rows.Take(take).Select(View)], cancellationToken);
        var next = rows.Count > take ? new AuditCursor(page[^1].OccurredAt, page[^1].Id) : (AuditCursor?)null;
        return new AuditPage(page, next);
    }

    private static IQueryable<AuditEntry> Filtered(IQueryable<AuditEntry> query, AuditFilter filter)
    {
        if (!string.IsNullOrWhiteSpace(filter.EntityType))
        {
            query = query.Where(entry => entry.EntityType == filter.EntityType);
        }

        if (!string.IsNullOrWhiteSpace(filter.EntityId))
        {
            query = query.Where(entry => entry.EntityId == filter.EntityId);
        }

        if (filter.UserId is { } userId)
        {
            query = query.Where(entry => entry.UserId == userId);
        }

        if (!string.IsNullOrWhiteSpace(filter.Action))
        {
            query = query.Where(entry => entry.Action == filter.Action);
        }

        if (filter.From is { } from)
        {
            query = query.Where(entry => entry.OccurredAt >= from);
        }

        if (filter.To is { } to)
        {
            query = query.Where(entry => entry.OccurredAt < to);
        }

        return query;
    }

    private static AuditEntryView View(AuditEntry entry) => new(
        entry.Id.Value,
        entry.EntityType,
        entry.EntityId,
        entry.Action,
        AuditChangesReader.Read(entry.Changes),
        entry.UserId,
        entry.OccurredAt,
        entry.CorrelationId);
}
