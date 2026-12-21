using System.Text.Json.Nodes;

namespace ErpCore.Modules.Metadata.Application;

/// <summary>
/// Produces the definition a company actually gets: its base definition with the company's overlay applied. The overlay can
/// relabel, hide, reorder and append fields, but the structural half of a base field (name, type, required, reference, options) is
/// read from the base only, so no overlay can change what a base field means. A company's own entity has no base: it starts from
/// the overlay alone.
/// </summary>
internal static class OverlayMerger
{
    /// <summary>The four properties an overlay may set on a base field.</summary>
    private static readonly string[] BaseFieldProperties = ["label", "hidden", "filterable", "sortable"];

    /// <summary>Merges <paramref name="overlay"/> over <paramref name="baseDefinition"/> (null for a company's own entity).</summary>
    public static JsonObject Merge(JsonObject? baseDefinition, JsonObject overlay, string entity)
    {
        JsonObject merged;
        JsonArray fields;
        if (baseDefinition is null)
        {
            merged = new JsonObject
            {
                ["name"] = entity,
                ["label"] = overlay["label"]?.DeepClone() ?? new JsonObject { ["en"] = entity },
            };
            fields = new JsonArray();
            merged["fields"] = fields;
        }
        else
        {
            merged = (JsonObject)baseDefinition.DeepClone();
            fields = merged["fields"]!.AsArray();
            if (overlay["label"] is JsonObject label)
            {
                merged["label"] = label.DeepClone();
            }
        }

        if (overlay["baseFields"] is JsonObject baseFields)
        {
            foreach (var (name, patch) in baseFields)
            {
                var field = fields.OfType<JsonObject>()
                    .FirstOrDefault(candidate => candidate["name"]?.GetValue<string>() == name);
                if (field is null || patch is not JsonObject changes)
                {
                    // Unknown names are refused before the merge; an empty patch changes nothing.
                    continue;
                }

                foreach (var property in BaseFieldProperties)
                {
                    if (changes[property] is { } value)
                    {
                        field[property] = value.DeepClone();
                    }
                }
            }
        }

        if (overlay["customFields"] is JsonArray customFields)
        {
            foreach (var field in customFields)
            {
                fields.Add(field?.DeepClone());
            }
        }

        if (overlay["order"] is JsonArray order)
        {
            Reorder(fields, order);
        }

        // A company that customized the form gets its own form, entire: a later release cannot push base form improvements into it.
        if (overlay["form"] is JsonObject form)
        {
            merged["form"] = form.DeepClone();
        }

        return merged;
    }

    /// <summary>Puts the listed names first, in their order; unlisted fields keep their relative order after them.</summary>
    private static void Reorder(JsonArray fields, JsonArray order)
    {
        var rank = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < order.Count; index++)
        {
            if (order[index]?.GetValue<string>() is { } name)
            {
                rank.TryAdd(name, index);
            }
        }

        var ordered = fields
            .Select((field, index) => (Field: field, Index: index, Rank: Rank(field, rank)))
            .OrderBy(entry => entry.Rank)
            .ThenBy(entry => entry.Index)
            .Select(entry => entry.Field)
            .ToList();

        fields.Clear();
        foreach (var field in ordered)
        {
            fields.Add(field);
        }
    }

    private static int Rank(JsonNode? field, Dictionary<string, int> rank) =>
        field is JsonObject definition
        && definition["name"]?.GetValue<string>() is { } name
        && rank.TryGetValue(name, out var position)
            ? position
            : int.MaxValue;
}
