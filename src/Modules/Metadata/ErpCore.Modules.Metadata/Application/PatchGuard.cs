using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Metadata.Application;

/// <summary>
/// What a JSON Patch may and may not touch in an overlay. An overlay can only present a base definition differently and add a
/// company's own fields: a base field's name, type, required flag, reference and options are never reachable, a custom field's name
/// and reference never change, and a custom field is never removed (it is archived, so its stored values stay readable).
/// <c>test</c> is allowed on any path, because it changes nothing.
/// </summary>
internal static partial class PatchGuard
{
    public const int MaxOperations = 200;

    /// <summary>The four properties of a base field an overlay may change.</summary>
    private static readonly HashSet<string> BaseFieldProperties =
        new(["label", "hidden", "filterable", "sortable"], StringComparer.Ordinal);

    /// <summary>The properties of a custom field a patch may change once it exists.</summary>
    private static readonly HashSet<string> CustomFieldProperties = new(
        [
            "label", "required", "maxLength", "precision", "options", "filterable", "sortable", "personal", "archived",
            "hidden", "type",
        ],
        StringComparer.Ordinal);

    /// <summary>Returns <see cref="Result.Success"/> when every operation is allowed, else the refusal naming the operation and path.</summary>
    public static Result Check(JsonNode? patch)
    {
        if (patch is not JsonArray operations)
        {
            return Result.Failure(new Error("metadata.patch_not_allowed", "A patch is a JSON array of operations."));
        }

        if (operations.Count > MaxOperations)
        {
            return Result.Failure(new Error(
                "metadata.limit_exceeded",
                $"A patch may hold at most {MaxOperations} operations; this one holds {operations.Count}."));
        }

        for (var index = 0; index < operations.Count; index++)
        {
            if (operations[index] is not JsonObject operation
                || operation["op"]?.GetValueKind() != System.Text.Json.JsonValueKind.String
                || operation["path"]?.GetValueKind() != System.Text.Json.JsonValueKind.String)
            {
                return Result.Failure(new Error(
                    "metadata.patch_not_allowed",
                    $"Operation {index} needs a string 'op' and a string 'path'."));
            }

            var refusal = Check(operation["op"]!.GetValue<string>(), operation["path"]!.GetValue<string>());
            if (refusal is not null)
            {
                return Result.Failure(refusal);
            }
        }

        return Result.Success();
    }

    private static Error? Check(string operation, string path)
    {
        // A test changes nothing, so it may look anywhere.
        if (operation == "test")
        {
            return null;
        }

        if (operation is not ("add" or "replace" or "remove"))
        {
            return NotAllowed(operation, path);
        }

        string[] segments = path.StartsWith('/') ? path[1..].Split('/') : [];
        if (segments.Length == 0 || !JsonPointerSyntax.IsValid(path))
        {
            return NotAllowed(operation, path);
        }

        return segments[0] switch
        {
            "label" when segments.Length == 1 || operation != "remove" => null,
            "label" => NotAllowed(operation, path),
            "order" => segments.Length == 1 ? null : NotAllowed(operation, path),
            "form" => null,
            // Which module stores an entity is fixed when the definition ships; an overlay changes how it is presented, never where.
            "source" => new Error(
                "metadata.source_immutable",
                "The source of an entity is fixed by the module that stores it."),
            "baseFields" => CheckBaseField(segments, operation, path),
            "customFields" => CheckCustomField(segments, operation, path),
            _ => NotAllowed(operation, path),
        };
    }

    private static Error? CheckBaseField(string[] segments, string operation, string path)
    {
        if (segments.Length < 2 || !BaseName().IsMatch(segments[1]))
        {
            return NotAllowed(operation, path);
        }

        // The whole entry, or one of the four properties it may carry (or a language inside a label).
        return segments.Length == 2 || BaseFieldProperties.Contains(segments[2]) ? null : NotAllowed(operation, path);
    }

    private static Error? CheckCustomField(string[] segments, string operation, string path)
    {
        if (segments.Length == 2 && segments[1] == "-")
        {
            return operation == "add" ? null : NotAllowed(operation, path);
        }

        if (segments.Length < 2 || !int.TryParse(segments[1], out _))
        {
            return NotAllowed(operation, path);
        }

        if (segments.Length == 2)
        {
            // Removing a field would orphan the values records already hold; archiving keeps them.
            return operation == "remove"
                ? new Error("metadata.remove_refused", $"A custom field cannot be removed; archive it instead: '{path}'.")
                : NotAllowed(operation, path);
        }

        if (segments[2] is "name" or "reference")
        {
            return new Error(
                "metadata.field_immutable",
                $"A custom field's name and reference cannot change once records may hold them: '{path}'.");
        }

        return CustomFieldProperties.Contains(segments[2]) && operation != "remove"
            ? null
            : NotAllowed(operation, path);
    }

    private static Error NotAllowed(string operation, string path) =>
        new("metadata.patch_not_allowed", $"The operation '{operation}' on '{path}' is not allowed in an overlay.");

    [GeneratedRegex("^[a-z][A-Za-z0-9]*$")]
    private static partial Regex BaseName();
}

/// <summary>A JSON Pointer is only a path into the document when every <c>~</c> is <c>~0</c> and every <c>/</c> is <c>~1</c>.</summary>
internal static partial class JsonPointerSyntax
{
    public static bool IsValid(string pointer) => !Unescaped().IsMatch(pointer);

    [GeneratedRegex("~(?![01])")]
    private static partial Regex Unescaped();
}
