using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Ledger.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Ledger.Infrastructure;

/// <summary>
/// The <c>ILedgerBalanceQuery</c>: what the reports reconcile against. It reads the journal and the recorded failures, never the
/// documents, and it never posts or retries.
/// </summary>
internal sealed class LedgerBalanceQuery(LedgerDbContext db, ITenantContext tenant, ITenantProfileQuery profiles) : ILedgerBalanceQuery
{
    public async Task<LedgerTurnover> TurnoverAsync(
        string role,
        DateOnly? from,
        DateOnly? until,
        CancellationToken cancellationToken)
    {
        // Plan I: bound a report read so a runaway query is cancelled, not left holding a connection.
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        ArgumentException.ThrowIfNullOrWhiteSpace(role);

        // The role family: revenue is posted as revenue_goods or revenue_services, with optional .rate overrides of the template.
        var roles = await db.AccountRoles.AsNoTracking()
            .Where(mapping => mapping.Role == role
                || mapping.Role.StartsWith(role + "_")
                || mapping.Role.StartsWith(role + "."))
            .Select(mapping => mapping.AccountCode)
            .ToListAsync(cancellationToken);
        var currency = (await profiles.GetCurrentAsync(cancellationToken)
            ?? throw new InvalidOperationException("The ledger is read inside a company.")).BaseCurrency;
        if (roles.Count == 0)
        {
            return new LedgerTurnover(0m, 0m, currency.Code);
        }

        var codes = roles.Distinct(StringComparer.Ordinal).ToList();
        var lines = db.JournalLines.AsNoTracking().Where(line => codes.Contains(line.AccountCode));

        // Only the entry knows the date. With no date to look at, every line of the accounts counts and the entries are not read.
        if (from is not null || until is not null)
        {
            var start = from ?? DateOnly.MinValue;
            var end = until ?? DateOnly.MaxValue;
            lines = from line in lines
                    join entry in db.JournalEntries.AsNoTracking() on line.EntryId equals entry.Id
                    where entry.Date >= start && entry.Date <= end
                    select line;
        }

        var totals = await lines
            .GroupBy(line => 1)
            .Select(group => new { Debit = group.Sum(line => line.Debit), Credit = group.Sum(line => line.Credit) })
            .FirstOrDefaultAsync(cancellationToken);

        return new LedgerTurnover(totals?.Debit ?? 0m, totals?.Credit ?? 0m, currency.Code);
    }

    public async Task<IReadOnlySet<Guid>> PostedSourceIdsAsync(
        string sourceType,
        DateOnly? from,
        DateOnly? until,
        CancellationToken cancellationToken)
    {
        // Plan I: bound a report read so a runaway query is cancelled, not left holding a connection.
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceType);

        var query = db.JournalEntries.AsNoTracking().Where(entry => entry.SourceType == sourceType);
        if (from is { } start)
        {
            query = query.Where(entry => entry.Date >= start);
        }

        if (until is { } end)
        {
            query = query.Where(entry => entry.Date <= end);
        }

        var ids = await query.Select(entry => entry.SourceEventId).ToListAsync(cancellationToken);
        return ids.ToHashSet();
    }

    public async Task<IReadOnlySet<Guid>> FailedSourceIdsAsync(string sourceType, CancellationToken cancellationToken)
    {
        // Plan I: bound a report read so a runaway query is cancelled, not left holding a connection.
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceType);

        // A failure has no document date: it happened when the message was handled. It counts whenever the document is in scope, so the
        // caller intersects with the documents it is reporting on.
        var ids = await db.PostingFailures.AsNoTracking()
            .Where(failure => failure.SourceType == sourceType && failure.ResolvedAt == null)
            .Select(failure => failure.SourceEventId)
            .ToListAsync(cancellationToken);
        return ids.ToHashSet();
    }

    public Task<int> UnresolvedFailureCountAsync(CancellationToken cancellationToken)
    {
        // Plan I: bound a report read so a runaway query is cancelled, not left holding a connection.
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        return db.PostingFailures.CountAsync(failure => failure.ResolvedAt == null, cancellationToken);
    }

    public async Task<IReadOnlySet<Guid>> ReversedSourceIdsAsync(
        string sourceType,
        IReadOnlyCollection<Guid> sourceIds,
        CancellationToken cancellationToken)
    {
        // Plan I: bound a report read so a runaway query is cancelled, not left holding a connection.
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceType);
        ArgumentNullException.ThrowIfNull(sourceIds);

        if (tenant.Current is not { } tenantId)
        {
            throw new InvalidOperationException("The ledger is read inside a company.");
        }

        if (sourceIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var wanted = sourceIds.Distinct().ToList();
        var ids = await (
            from entry in db.JournalEntries.AsNoTracking()
            where entry.TenantId == tenantId
                && entry.SourceType == sourceType
                && wanted.Contains(entry.SourceEventId)
                && db.JournalEntries.AsNoTracking().Any(reversal =>
                    reversal.TenantId == tenantId && reversal.ReversesEntryId == entry.Id)
            select entry.SourceEventId).ToListAsync(cancellationToken);
        return ids.ToHashSet();
    }
}
