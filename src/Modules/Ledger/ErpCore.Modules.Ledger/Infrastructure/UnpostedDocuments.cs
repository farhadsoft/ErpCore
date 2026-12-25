using ErpCore.Modules.Ledger.Application;
using ErpCore.Modules.Ledger.Contracts;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Ledger.Infrastructure;

/// <summary>
/// The current company's documents that should have a journal entry and have none: what the modules say is due, less what the journal
/// has. It only reads; a refused posting is among them, because it is not in the journal either.
/// </summary>
internal sealed class UnpostedDocuments(LedgerDbContext db, IEnumerable<IJournalDueQuery> modules)
{
    /// <summary>How many ids one lookup asks for.</summary>
    private const int Chunk = 10_000;

    public async Task<IReadOnlyList<JournalDue>> FindAsync(
        DateTimeOffset? from,
        DateTimeOffset before,
        CancellationToken cancellationToken)
    {
        // Plan I: bound the read so a runaway query is cancelled, not left holding a connection.
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        var due = new List<JournalDue>();
        foreach (var module in modules)
        {
            due.AddRange(await module.DueAsync(from, before, cancellationToken));
        }

        var missing = new List<JournalDue>();
        foreach (var documents in due.GroupBy(document => document.Message))
        {
            // A message without a line throws here: the run fails and says so, instead of leaving its documents out.
            var sourceTypes = JournalMessages.SourceTypes[documents.Key];
            var booked = new HashSet<Guid>();
            foreach (var ids in documents.Select(document => document.SourceId).Chunk(Chunk))
            {
                booked.UnionWith(await db.JournalEntries.AsNoTracking()
                    .Where(entry => sourceTypes.Contains(entry.SourceType) && ids.Contains(entry.SourceEventId))
                    .Select(entry => entry.SourceEventId)
                    .ToListAsync(cancellationToken));
            }

            // Counts were not always posted, and an old one never will be. The oldest count the journal has tells when that began; a
            // company with none is not warned about counts.
            var countsSince = documents
                .Where(document => document.IsCount && booked.Contains(document.SourceId))
                .Min(document => (DateTimeOffset?)document.RecordedAt);
            missing.AddRange(documents.Where(document => !booked.Contains(document.SourceId)
                && (!document.IsCount || document.RecordedAt >= countsSince)));
        }

        return missing;
    }

    /// <summary>Which of these the ledger refused and nobody has resolved: the failures list shows them already.</summary>
    public async Task<IReadOnlySet<Guid>> RefusedAsync(CancellationToken cancellationToken) =>
        (await db.PostingFailures.AsNoTracking()
            .Where(failure => failure.ResolvedAt == null)
            .Select(failure => failure.SourceEventId)
            .ToListAsync(cancellationToken)).ToHashSet();
}
