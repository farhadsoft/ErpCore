using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Metadata.Domain;

/// <summary>
/// The pointer of one entity's overlay: which version is active (<c>0</c> means the base definition alone) and which version was
/// written last. Applying a change appends a version and activates it; a rollback only activates an older one, so nothing is ever
/// rewritten and two admins editing at once cannot silently overwrite each other: the loser's <c>BaseVersion</c> no longer matches
/// the head.
/// </summary>
internal sealed class EntityOverlayHead : ITenantOwned
{
    // EF Core materializes the entity through this constructor and the private setters.
    private EntityOverlayHead() => Entity = string.Empty;

    public EntityOverlayHead(TenantId tenantId, string entity, DateTimeOffset now)
    {
        Id = EntityOverlayHeadId.New();
        TenantId = tenantId;
        Entity = entity;
        ActiveVersion = 0;
        LatestVersion = 0;
        UpdatedAt = now;
    }

    public EntityOverlayHeadId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public string Entity { get; private set; }

    /// <summary>The version whose overlay is in force; <c>0</c> when the entity runs on its base definition.</summary>
    public int ActiveVersion { get; private set; }

    /// <summary>The highest version ever written for this entity and company.</summary>
    public int LatestVersion { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Activates an existing version (or <c>0</c>, the base definition). Writes no version of its own.</summary>
    public void Activate(int version, DateTimeOffset now)
    {
        if (version < 0 || version > LatestVersion)
        {
            throw new ArgumentOutOfRangeException(nameof(version), version, "Only the base definition or a written version can become active.");
        }

        ActiveVersion = version;
        UpdatedAt = now;
    }

    /// <summary>Takes the next version number and makes it the latest. The caller writes the version row with it and activates it.</summary>
    public int Append(DateTimeOffset now)
    {
        LatestVersion++;
        UpdatedAt = now;
        return LatestVersion;
    }
}
