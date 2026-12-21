using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Metadata.Application;
using ErpCore.Modules.Metadata.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace ErpCore.Modules.Metadata.Infrastructure;

/// <summary>
/// The <c>metadata</c> schema behind the overlay pipeline. A write locks the entity's head row, so the staleness check and the
/// append are one serialized unit: a second admin waits, then sees the first one's version. Two first-ever writers instead race on
/// the head's unique index and the loser reports a conflict.
/// </summary>
internal sealed class OverlayStore(MetadataDbContext db, ITenantContext tenant) : IOverlayStore
{
    private IDbContextTransaction? _transaction;

    public async Task<OverlaySnapshot> ReadAsync(string entity, CancellationToken cancellationToken)
    {
        var head = await db.OverlayHeads
            .AsNoTracking()
            .FirstOrDefaultAsync(candidate => candidate.Entity == entity, cancellationToken);
        return await SnapshotAsync(entity, head, cancellationToken);
    }

    public async Task<OverlaySnapshot> LockAsync(string entity, CancellationToken cancellationToken)
    {
        _transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The row-level policy narrows this to the caller's company; FOR UPDATE holds whatever it finds until this unit of work ends.
        var head = await db.OverlayHeads
            .FromSqlInterpolated($"SELECT * FROM metadata.entity_overlay_heads WHERE entity = {entity} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        return await SnapshotAsync(entity, head, cancellationToken);
    }

    public async Task<ApplyOutcome> AppendAsync(
        string entity,
        string document,
        DateTimeOffset now,
        Guid? userId,
        CancellationToken cancellationToken)
    {
        var tenantId = tenant.Current
            ?? throw new InvalidOperationException("An overlay is written inside a company; the tenant context is empty.");

        var head = await db.OverlayHeads.FirstOrDefaultAsync(candidate => candidate.Entity == entity, cancellationToken);
        if (head is null)
        {
            head = new EntityOverlayHead(tenantId, entity, now);
            db.OverlayHeads.Add(head);
        }

        var version = head.Append(now);
        db.OverlayVersions.Add(new EntityOverlayVersion(
            tenantId,
            entity,
            version,
            head.ActiveVersion,
            document,
            now,
            userId));
        head.Activate(version, now);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception)
            when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two writers created the head at once; the other one won, so this caller's base version is already history.
            db.ChangeTracker.Clear();
            return ApplyOutcome.Conflicted;
        }

        return new ApplyOutcome(false, version);
    }

    public async Task<ApplyOutcome> ActivateAsync(string entity, int version, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var head = await db.OverlayHeads.SingleOrDefaultAsync(candidate => candidate.Entity == entity, cancellationToken);
        if (head is null || version > head.LatestVersion)
        {
            // Nothing to activate against: the head moved out from under the caller.
            return ApplyOutcome.Conflicted;
        }

        head.Activate(version, now);
        await db.SaveChangesAsync(cancellationToken);
        return new ApplyOutcome(false, head.ActiveVersion);
    }

    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        if (_transaction is null)
        {
            return;
        }

        await _transaction.CommitAsync(cancellationToken);
        await _transaction.DisposeAsync();
        _transaction = null;
    }

    public async Task RollbackAsync(CancellationToken cancellationToken)
    {
        if (_transaction is null)
        {
            return;
        }

        try
        {
            await _transaction.RollbackAsync(cancellationToken);
        }
        catch (InvalidOperationException)
        {
            // The transaction already completed (a failed save rolls it back itself); there is nothing left to undo.
        }
        finally
        {
            await _transaction.DisposeAsync();
            _transaction = null;
            db.ChangeTracker.Clear();
        }
    }

    public async Task<IReadOnlyList<string>> DocumentsAsync(string entity, CancellationToken cancellationToken) =>
        await db.OverlayVersions
            .AsNoTracking()
            .Where(version => version.Entity == entity)
            .OrderBy(version => version.Version)
            .Select(version => version.Document)
            .ToListAsync(cancellationToken);

    public async Task<OverlayVersions> VersionsAsync(string entity, CancellationToken cancellationToken)
    {
        var head = await db.OverlayHeads
            .AsNoTracking()
            .FirstOrDefaultAsync(candidate => candidate.Entity == entity, cancellationToken);
        if (head is null)
        {
            return new OverlayVersions(0, []);
        }

        var active = head.ActiveVersion;
        var rows = await db.OverlayVersions
            .AsNoTracking()
            .Where(version => version.Entity == entity)
            .OrderByDescending(version => version.Version)
            .Select(version => new OverlayVersionRow(
                version.Version,
                version.BasedOn,
                version.CreatedAt,
                version.CreatedBy,
                version.Version == active))
            .ToListAsync(cancellationToken);

        return new OverlayVersions(active, rows);
    }

    public async Task<IReadOnlyList<string>> ActiveCustomEntitiesAsync(CancellationToken cancellationToken) =>
        await db.OverlayHeads
            .AsNoTracking()
            // The explicit escape keeps the underscore of the x_ prefix literal, so an entity merely starting with x never counts.
            .Where(head => head.ActiveVersion > 0 && EF.Functions.Like(head.Entity, "x\\_%", "\\"))
            .Select(head => head.Entity)
            .ToListAsync(cancellationToken);

    private async Task<OverlaySnapshot> SnapshotAsync(string entity, EntityOverlayHead? head, CancellationToken cancellationToken)
    {
        if (head is null)
        {
            return OverlaySnapshot.None;
        }

        if (head.ActiveVersion == 0)
        {
            return new OverlaySnapshot(true, 0, "{}");
        }

        var document = await db.OverlayVersions
            .AsNoTracking()
            .Where(version => version.Entity == entity && version.Version == head.ActiveVersion)
            .Select(version => version.Document)
            .FirstOrDefaultAsync(cancellationToken);

        return new OverlaySnapshot(true, head.ActiveVersion, document ?? "{}");
    }
}
