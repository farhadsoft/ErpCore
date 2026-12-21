using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Audit.Domain;

/// <summary>
/// One change of one company, as the audit trail keeps it. Append-only: the table takes its grants from
/// <see cref="TablePrivileges.AppendOnly"/> and a statement trigger refuses updates and deletes for everyone but the NOLOGIN role that
/// owns the retention and erasure functions (migration <c>AddAuditMaintenance</c>).
/// </summary>
internal sealed class AuditEntry : ITenantOwned
{
    // EF Core materializes the entity through this constructor and the private setters.
    private AuditEntry()
    {
        EntityType = string.Empty;
        EntityId = string.Empty;
        Action = string.Empty;
        Changes = "[]";
    }

    public AuditEntry(
        TenantId tenantId,
        string entityType,
        string entityId,
        string action,
        string changes,
        Guid? userId,
        DateTimeOffset occurredAt,
        string? correlationId)
    {
        Id = AuditEntryId.New();
        TenantId = tenantId;
        EntityType = entityType;
        EntityId = entityId;
        Action = action;
        Changes = changes;
        UserId = userId;
        OccurredAt = occurredAt;
        CorrelationId = correlationId;
    }

    public AuditEntryId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public string EntityType { get; private set; }

    public string EntityId { get; private set; }

    public string Action { get; private set; }

    /// <summary>The changed fields as a JSON array of <c>{ field, old, new }</c>.</summary>
    public string Changes { get; private set; }

    /// <summary>Who did it. <c>null</c> for a change the system made (a migration, a start-up seeder).</summary>
    public Guid? UserId { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public string? CorrelationId { get; private set; }
}
