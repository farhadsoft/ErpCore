using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ErpCore.Modules.Ai.Application;
using ErpCore.Modules.Metadata.Contracts;
using Json.Patch;
using Json.Schema;

namespace ErpCore.Modules.Ai.Tests.Compiler;

/// <summary>
/// The product entity as the compiler gets it: the shipped base definition, an active overlay with three custom fields (one of them
/// personal, one an enum) and the effective definition the reader would merge from both.
/// </summary>
internal static partial class CompilerFixture
{
    public const int OverlayVersion = 4;

    public static EntityConfiguration Product()
    {
        var definition = (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(
            Repo.Root, "src", "Modules", "Metadata", "ErpCore.Modules.Metadata", "Definitions", "product.json")))!;
        var overlay = new JsonObject
        {
            ["baseFields"] = new JsonObject { ["code"] = new JsonObject { ["sortable"] = true } },
            ["customFields"] = new JsonArray(
                new JsonObject { ["name"] = "x_color", ["type"] = "string", ["label"] = new JsonObject { ["en"] = "Color" } },
                new JsonObject
                {
                    ["name"] = "x_contact_email",
                    ["type"] = "string",
                    ["personal"] = true,
                    ["label"] = new JsonObject { ["en"] = "Contact e-mail" },
                },
                new JsonObject
                {
                    ["name"] = "x_grade",
                    ["type"] = "enum",
                    ["label"] = new JsonObject { ["en"] = "Grade" },
                    ["options"] = new JsonArray(
                        new JsonObject { ["value"] = "a", ["label"] = new JsonObject { ["en"] = "A" } },
                        new JsonObject { ["value"] = "b", ["label"] = new JsonObject { ["en"] = "B" } }),
                }),
        };

        foreach (var field in overlay["customFields"]!.AsArray())
        {
            definition["fields"]!.AsArray().Add(field!.DeepClone());
        }

        return new EntityConfiguration("product", definition, overlay, OverlayVersion);
    }

    public static ToolCall Call(string name, object arguments) =>
        new(name, JsonSerializer.SerializeToNode(arguments)!.AsObject());

    public static ToolCall Call(string name, string argumentsJson) =>
        new(name, JsonNode.Parse(argumentsJson)!.AsObject());

    /// <summary>
    /// The paths and operations the overlay vocabulary allows (Design 2): only <c>add</c>, only into a custom field by index
    /// or appended, a base field's presentation, the label, the order or the form. Never <c>source</c>, never a removal.
    /// </summary>
    public static bool IsAllowed(JsonNode? operation, out string why)
    {
        why = "";
        if (operation is not JsonObject op || op["op"]?.GetValue<string>() != "add" || op["path"]?.GetValue<string>() is not { } path)
        {
            why = $"not an add operation: {operation?.ToJsonString()}";
            return false;
        }

        if (!AllowedPath().IsMatch(path))
        {
            why = $"path '{path}' is outside the overlay vocabulary";
            return false;
        }

        if (op.ToJsonString().Contains("\"source\":", StringComparison.Ordinal))
        {
            why = $"'{path}' carries a source member";
            return false;
        }

        if (path == "/customFields/-"
            && (op["value"]?["name"]?.GetValue<string>() is not { } name || !CustomName().IsMatch(name) || name.Length > 50))
        {
            why = $"'{path}' adds a field without a valid custom name";
            return false;
        }

        return true;
    }

    /// <summary>The compiled patch applied to the overlay must still satisfy the overlay JSON Schema the Studio validates against.</summary>
    public static void AssertOverlayStaysValid(EntityConfiguration configuration, JsonArray operations)
    {
        var overlay = (JsonObject)configuration.Overlay.DeepClone();
        overlay["baseFields"] ??= new JsonObject();
        overlay["customFields"] ??= new JsonArray();
        var patch = operations.Deserialize<JsonPatch>()!;
        var applied = patch.Apply(overlay);
        Assert.True(applied.IsSuccess, applied.Error);

        using var document = JsonDocument.Parse(applied.Result!.ToJsonString());
        var results = OverlaySchema.Value.Evaluate(document.RootElement, new EvaluationOptions { OutputFormat = OutputFormat.List });
        Assert.True(
            results.IsValid,
            string.Join("; ", (results.Details ?? []).Where(d => d.Errors is not null).SelectMany(d => d.Errors!.Select(e => $"{d.InstanceLocation}: {e.Value}"))));
    }

    private static readonly Lazy<JsonSchema> OverlaySchema = new(() =>
    {
        var registry = new SchemaRegistry();
        var options = new BuildOptions { Dialect = Dialect.Draft202012, SchemaRegistry = registry };
        registry.Register(JsonSchema.FromText(File.ReadAllText(Path.Combine(Repo.Root, "schemas", "entity-definition.schema.json")), options));
        return JsonSchema.FromText(File.ReadAllText(Path.Combine(Repo.Root, "schemas", "entity-overlay.schema.json")), options);
    });

    [GeneratedRegex(@"^(?:/customFields/-|/customFields/\d+/(?:label|hidden|archived|filterable|sortable|required|options|personal)|/baseFields/[a-z][A-Za-z0-9]*(?:/(?:label|hidden|filterable|sortable))?|/label|/order|/form)$")]
    private static partial Regex AllowedPath();

    [GeneratedRegex("^x_[a-z0-9]+(?:_[a-z0-9]+)*$")]
    private static partial Regex CustomName();
}

internal static class Repo
{
    public static string Root { get; } = Find();

    private static string Find()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "schemas", "entity-overlay.schema.json")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The repository root (schemas/entity-overlay.schema.json) is not above the test output directory.");
    }
}
