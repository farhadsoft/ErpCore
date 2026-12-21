using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Metadata.Domain;

/// <summary>
/// One version of a company's overlay on an entity definition. Append-only: a version is written once and never changed or
/// deleted, so a rollback only moves the head, and the history of every field (a type that was once declared, a field that once
/// held personal data) stays readable. The table takes <see cref="TablePrivileges.AppendOnly"/> and
/// <see cref="RlsSql.PreventMutation"/> in the migration that creates it.
/// </summary>
internal sealed class EntityOverlayVersion : ITenantOwned
{
    /// <summary>An overlay written by applying a JSON Patch (the only kind so far; the column keeps room for more).</summary>
    public const string ChangeKind = "change";

    // EF Core materializes the entity through this constructor and the private setters.
    private EntityOverlayVersion()
    {
        Entity = string.Empty;
        Document = "{}";
        Kind = ChangeKind;
    }

    public EntityOverlayVersion(
        TenantId tenantId,
        string entity,
        int version,
        int basedOn,
        string document,
        DateTimeOffset createdAt,
        Guid? createdBy)
    {
        Id = EntityOverlayVersionId.New();
        TenantId = tenantId;
        Entity = entity;
        Version = version;
        BasedOn = basedOn;
        Document = document;
        Kind = ChangeKind;
        CreatedAt = createdAt;
        CreatedBy = createdBy;
    }

    public EntityOverlayVersionId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    /// <summary>The entity the overlay belongs to: a base definition's name, or a company's own <c>x_</c> entity.</summary>
    public string Entity { get; private set; }

    /// <summary>1-based and gapless per tenant and entity; the head's <c>LatestVersion</c> names the last one written.</summary>
    public int Version { get; private set; }

    /// <summary>The active version this one was applied on top of (0 when the base definition was active).</summary>
    public int BasedOn { get; private set; }

    /// <summary>The overlay document as JSON (<c>entity-overlay.schema.json</c>), stored as <c>jsonb</c>.</summary>
    public string Document { get; private set; }

    public string Kind { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Who applied it. <c>null</c> for a change the system made.</summary>
    public Guid? CreatedBy { get; private set; }
}
