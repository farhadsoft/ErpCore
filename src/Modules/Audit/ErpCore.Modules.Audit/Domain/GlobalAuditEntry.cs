using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Audit.Domain;

/// <summary>
/// One change of a row that belongs to no company (a user, an OpenIddict client). A company's own rows are not here: its id is a
/// <c>TenantId</c>, so the capture attributes them to the company and they stay in <c>audit.entries</c>. There is no tenant to filter
/// on, so the table is global; it is append-only all the same.
/// </summary>
[TenantGlobal]
internal sealed class GlobalAuditEntry
{
    // EF Core materializes the entity through this constructor and the private setters.
    private GlobalAuditEntry()
    {
        EntityType = string.Empty;
        EntityId = string.Empty;
        Action = string.Empty;
        Changes = "[]";
    }

    public GlobalAuditEntry(
        string entityType,
        string entityId,
        string action,
        string changes,
        Guid? userId,
        Guid? entityTenantId,
        DateTimeOffset occurredAt,
        string? correlationId)
    {
        Id = AuditEntryId.New();
        EntityType = entityType;
        EntityId = entityId;
        Action = action;
        Changes = changes;
        UserId = userId;
        EntityTenantId = entityTenantId;
        OccurredAt = occurredAt;
        CorrelationId = correlationId;
    }

    public AuditEntryId Id { get; private set; }

    public string EntityType { get; private set; }

    public string EntityId { get; private set; }

    public string Action { get; private set; }

    public string Changes { get; private set; }

    public Guid? UserId { get; private set; }

    /// <summary>The company the row belonged to, when it had one.</summary>
    public Guid? EntityTenantId { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public string? CorrelationId { get; private set; }
}
