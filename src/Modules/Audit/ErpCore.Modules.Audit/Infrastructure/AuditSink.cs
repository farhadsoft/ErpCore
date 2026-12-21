using ErpCore.Infrastructure.Auditing;
using ErpCore.Modules.Audit.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ErpCore.Modules.Audit.Infrastructure;

/// <summary>
/// Writes the collected records: a row of a company goes to <c>audit.entries</c>, a global row to <c>audit.global_entries</c>. When the
/// context that made the change has an open transaction, the audit rows join it on the same connection, so a change and its entry commit
/// or roll back together.
/// </summary>
internal sealed class AuditSink(AuditDbContext db) : IAuditSink
{
    public async Task WriteAsync(IReadOnlyList<AuditRecord> records, DbContext source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(source);

        foreach (var record in records)
        {
            var changes = AuditChanges.Serialize(record.Changes);
            if (record.TenantId is { } tenantId)
            {
                db.Entries.Add(new AuditEntry(
                    new SharedKernel.TenantId(tenantId),
                    record.EntityType,
                    record.EntityId,
                    record.Action,
                    changes,
                    record.UserId,
                    record.OccurredAt,
                    record.CorrelationId));
            }
            else
            {
                db.GlobalEntries.Add(new GlobalAuditEntry(
                    record.EntityType,
                    record.EntityId,
                    record.Action,
                    changes,
                    record.UserId,
                    entityTenantId: null,
                    record.OccurredAt,
                    record.CorrelationId));
            }
        }

        // Every save runs in a transaction (ModuleDbContext opens one when the caller did not), and the audit rows join it on the same
        // connection: the change and its entry commit or roll back together.
        var transaction = source.Database.CurrentTransaction
            ?? throw new InvalidOperationException("A save must run in a transaction, or its audit entry cannot be atomic with it.");
        db.Database.SetDbConnection(source.Database.GetDbConnection(), contextOwnsConnection: false);
        await db.Database.UseTransactionAsync(transaction.GetDbTransaction(), cancellationToken);

        await db.SaveChangesAsync(cancellationToken);

        // The source owns the transaction and completes it after this save. Let it go here: a scoped audit context that keeps holding
        // a completed transaction breaks the next write or read on it.
        await db.Database.UseTransactionAsync(null, cancellationToken);
    }
}
