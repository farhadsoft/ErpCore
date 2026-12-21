using System.Text.Encodings.Web;
using System.Text.Json;

namespace ErpCore.Modules.Audit.Application;

/// <summary>
/// Reads the stored <c>changes</c> column into one shape, whatever shape the row was written in. The trail is append-only, so rows
/// written by earlier versions stay as they are and the reader copes with them:
/// <list type="bullet">
/// <item>an array of <c>{ field, old, new }</c> (what the change capture writes) is read as it is;</item>
/// <item>an object (what an explicit event such as an export or a sign-in writes, e.g. <c>{ format, rowCount }</c>) becomes one
/// change per property, with the value as <c>new</c>;</item>
/// <item>a JSON string holding either of those is read once more;</item>
/// <item>anything else is kept as one <c>details</c> change, so nothing stored is ever hidden.</item>
/// </list>
/// A value that is not a string (a number, a flag, a nested object) is given as its compact JSON text. jsonb keeps an object's keys in
/// its own order, not the order they were written in.
/// </summary>
internal static class AuditChangesReader
{
    public const string DetailsField = "details";

    /// <summary>JSON as a person reads it: ə, ş and ğ stay letters instead of <c>\u0259</c> escapes. It goes into a file or a
    /// string value, never into HTML.</summary>
    public static readonly JsonSerializerOptions Readable = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static IReadOnlyList<AuditChangeView> Read(string? stored) => Read(stored, unwrapString: true);

    /// <summary>A JSON string is unwrapped once: the text inside it is read with <paramref name="unwrapString"/> off.</summary>
    private static List<AuditChangeView> Read(string? stored, bool unwrapString)
    {
        if (string.IsNullOrWhiteSpace(stored))
        {
            return [];
        }

        try
        {
            using var document = JsonDocument.Parse(stored);
            return Read(document.RootElement, unwrapString);
        }
        catch (JsonException)
        {
            return [new AuditChangeView(DetailsField, null, stored)];
        }
    }

    private static List<AuditChangeView> Read(JsonElement root, bool unwrapString) => root.ValueKind switch
    {
        JsonValueKind.Array => [.. root.EnumerateArray().Select(Change)],
        JsonValueKind.Object => [.. root.EnumerateObject().Select(property => new AuditChangeView(property.Name, null, Text(property.Value)))],
        JsonValueKind.String when unwrapString => Read(root.GetString(), unwrapString: false),
        JsonValueKind.Null or JsonValueKind.Undefined => [],
        _ => [new AuditChangeView(DetailsField, null, Text(root))],
    };

    private static AuditChangeView Change(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return new AuditChangeView(DetailsField, null, Text(element));
        }

        var field = Property(element, "field") is { ValueKind: JsonValueKind.String } name ? name.GetString() ?? string.Empty : string.Empty;
        return new AuditChangeView(field, Text(Property(element, "old")), Text(Property(element, "new")));
    }

    private static JsonElement? Property(JsonElement element, string name)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value;
            }
        }

        return null;
    }

    private static string? Text(JsonElement? value) => value switch
    {
        null => null,
        { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined } => null,
        { ValueKind: JsonValueKind.String } text => text.GetString(),
        // Re-written rather than raw: jsonb hands its text back with its own spacing, and a reader should see compact JSON.
        { } other => JsonSerializer.Serialize(other, Readable),
    };
}
