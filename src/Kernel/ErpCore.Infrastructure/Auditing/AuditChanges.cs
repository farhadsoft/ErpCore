using System.Text.Json;

namespace ErpCore.Infrastructure.Auditing;

/// <summary>
/// The one JSON shape of a trail row's changes: an array of <c>{ field, old, new }</c> objects. Every write path serializes through
/// here, so the retention and erasure functions always find the same shape to match.
/// </summary>
public static class AuditChanges
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string Serialize(IReadOnlyList<AuditFieldChange> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        return JsonSerializer.Serialize(changes.Select(change => new { field = change.Field, old = change.Old, @new = change.New }), Json);
    }
}
