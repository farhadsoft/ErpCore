using ErpCore.Modules.Ledger.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace ErpCore.Modules.Ledger.Infrastructure;

/// <summary>
/// The only way into the journal: an entry, its lines and the day totals they add to, in the caller's transaction. An architecture
/// test refuses any other code that adds a journal row, because a total that missed one would be wrong without a sign.
/// </summary>
internal sealed class JournalWriter(LedgerDbContext db)
{
    /// <summary>
    /// Stores the entries in the order given, then adds them to the totals, once and last. The caller has begun the transaction, holds
    /// the company's chart lock (<see cref="LedgerDbContext.LockChartAsync"/>) and commits.
    /// </summary>
    public async Task WriteAsync(IReadOnlyList<JournalPart> parts, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction?.GetDbTransaction() is not NpgsqlTransaction { Connection: { } connection } transaction)
        {
            throw new InvalidOperationException("The journal and its totals are written in one transaction.");
        }

        foreach (var (entry, lines) in parts)
        {
            db.JournalEntries.Add(entry);
            db.JournalLines.AddRange(lines.Select((line, index) => JournalLineRow.From(entry.TenantId, entry.Id, index + 1, line)));

            // Each entry on its own: two concurrent deliveries take the keys of the entries in the same order, so neither deadlocks.
            await db.SaveChangesAsync(cancellationToken);
        }

        // Prepared once for each pooled connection. One entry a statement: with an array of ids PostgreSQL plans anew every time.
        await using var totals = new NpgsqlBatch(connection, transaction);
        foreach (var (entry, _) in parts)
        {
            foreach (var sql in new[] { JournalTotalsSql.AddAccountDays, JournalTotalsSql.AddSourceDays })
            {
                totals.BatchCommands.Add(new NpgsqlBatchCommand(sql) { Parameters = { new NpgsqlParameter<Guid>("id", entry.Id.Value) } });
            }
        }

        await totals.PrepareAsync(cancellationToken);
        await totals.ExecuteNonQueryAsync(cancellationToken);
    }
}

/// <summary>An entry and its lines in their order.</summary>
internal sealed record JournalPart(JournalEntry Entry, IReadOnlyList<JournalLine> Lines);
