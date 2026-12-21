using System.Text.Json.Nodes;

namespace ErpCore.Modules.Metadata.Application;

/// <summary>What one custom field name was declared as, in the most recent overlay version that mentions it.</summary>
internal sealed record FieldHistory(string Type, bool Personal);

/// <summary>
/// The union of every custom field name an entity has ever had, across all its overlay versions (archived and rolled back ones
/// included). A name is permanent: records keep values under it even after the field is archived or its version rolled back, so
/// re-adding the name with another type, or ceasing to call it personal, would silently reinterpret data that is already stored.
/// </summary>
internal static class OverlayHistory
{
    /// <summary>Later documents win: pass them oldest first.</summary>
    public static IReadOnlyDictionary<string, FieldHistory> From(IEnumerable<string> documents)
    {
        var history = new Dictionary<string, FieldHistory>(StringComparer.Ordinal);
        foreach (var document in documents)
        {
            if (JsonNode.Parse(document) is not JsonObject overlay || overlay["customFields"] is not JsonArray fields)
            {
                continue;
            }

            foreach (var field in fields.OfType<JsonObject>())
            {
                var name = field["name"]?.GetValue<string>();
                var type = field["type"]?.GetValue<string>();
                if (name is null || type is null)
                {
                    continue;
                }

                var personal = field["personal"] is JsonValue value && value.TryGetValue<bool>(out var flag) && flag;
                history[name] = new FieldHistory(type, personal);
            }
        }

        return history;
    }
}
