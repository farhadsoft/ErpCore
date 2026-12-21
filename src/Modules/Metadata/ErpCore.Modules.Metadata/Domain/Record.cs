using ErpCore.Infrastructure.Auditing;
using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Metadata.Domain;

/// <summary>
/// One row of a company's business data, shaped by the entity's definition: the values a company's own fields hold, as JSONB, next to
/// the base fields once Phase 4 gives an entity a table of its own. Values are never deleted with a field: archiving or rolling back a
/// field keeps its keys here, invisible to the API but intact, which is why a field name may not be reused with another type.
///
/// <see cref="Version"/> is the optimistic concurrency token: two editors of the same row cannot both win, and the loser is told to
/// reload. The table takes <see cref="TablePrivileges.NoDelete"/>: a record is archived through its data, not removed.
/// </summary>
internal sealed class Record : ITenantOwned, IJsonPersonalData
{
    // EF Core materializes the entity through this constructor and the private setters.
    private Record()
    {
        Entity = string.Empty;
        Data = "{}";
    }

    public Record(TenantId tenantId, string entity, string data, DateTimeOffset now, Guid? userId)
    {
        Id = RecordId.New();
        TenantId = tenantId;
        Entity = entity;
        Data = data;
        Version = 1;
        CreatedAt = now;
        UpdatedAt = now;
        CreatedBy = userId;
        UpdatedBy = userId;
    }

    public RecordId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    /// <summary>The entity whose definition shapes <see cref="Data"/>.</summary>
    public string Entity { get; private set; }

    /// <summary>The values as JSON, stored as <c>jsonb</c>.</summary>
    public string Data { get; private set; }

    /// <summary>1 on creation, plus one per change; EF refuses an update whose original version no longer matches.</summary>
    public int Version { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid? CreatedBy { get; private set; }

    public Guid? UpdatedBy { get; private set; }

    /// <summary>
    /// The definition's personal custom fields, set by the service from the entity's definition (never stored). The audit trail asks
    /// for it through <see cref="PersonalKeys"/> and blanks exactly those values.
    /// </summary>
    public IReadOnlyCollection<string> PersonalFieldNames { get; set; } = [];

    public void Update(string data, DateTimeOffset now, Guid? userId)
    {
        Data = data;
        Version++;
        UpdatedAt = now;
        UpdatedBy = userId;
    }

    public IReadOnlyCollection<string> PersonalKeys(string propertyName) =>
        propertyName == nameof(Data) ? PersonalFieldNames : [];
}
