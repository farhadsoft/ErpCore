namespace ErpCore.Infrastructure.Auditing;

/// <summary>One field of a change: what it was and what it became. Redacted values are <c>***</c> or <c>[personal]</c>.</summary>
public sealed record AuditFieldChange(string Field, string? Old, string? New);

/// <summary>
/// One entity change as the audit trail keeps it. <see cref="EntityId"/> is the primary key (never redacted: it identifies the row), and
/// <see cref="TenantId"/> is the row's company — <c>null</c> for a global row.
/// </summary>
public sealed record AuditRecord(
    string EntityType,
    string EntityId,
    string Action,
    IReadOnlyList<AuditFieldChange> Changes,
    Guid? UserId,
    Guid? TenantId,
    DateTimeOffset OccurredAt,
    string? CorrelationId);

/// <summary>Where the audit records go. The Audit module implements it; the kernel only collects.</summary>
public interface IAuditSink
{
    /// <summary>
    /// Writes the records. <paramref name="source"/> is the context whose changes they describe: when it has a current transaction the
    /// sink joins it, so the change and its audit entry commit or roll back together.
    /// </summary>
    Task WriteAsync(IReadOnlyList<AuditRecord> records, Microsoft.EntityFrameworkCore.DbContext source, CancellationToken cancellationToken);
}
