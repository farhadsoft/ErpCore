using System.Text.Json;
using System.Text.Json.Nodes;
using ErpCore.Modules.Metadata.Application;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using Json.Patch;

namespace ErpCore.Modules.Metadata.Tests;

/// <summary>A patch built only from operations the guard allows: what an admin or the AI assistant can actually send.</summary>
internal sealed record OverlayPatch(string Json);

/// <summary>
/// Generates the allow-listed shapes: relabel and hide a base field, relabel the entity, reorder, append a custom field. The property
/// below asserts the guard accepts every one of them, so a shape the allow-list stops accepting fails there instead of slipping by.
/// </summary>
internal static class OverlayPatchGenerators
{
    private static readonly string[] BaseFieldNames = ["name", "taxId", "country", "email", "creditLimit"];

    private static readonly string[][] Orders =
    [
        BaseFieldNames,
        [.. BaseFieldNames.Reverse()],
        ["creditLimit", "name", "taxId", "country", "email"],
        ["email", "name"],
    ];

    private static readonly string[] SafeTypes = ["string", "text", "number", "date", "boolean"];

    internal static Gen<OverlayPatch> Patch() =>
        from count in Gen.Choose(1, 4)
        from operations in Gen.ListOf(Operation(), count)
        select new OverlayPatch(new JsonArray([.. operations]).ToJsonString());

    internal static Arbitrary<OverlayPatch> OverlayPatches() => Patch().ToArbitrary();

    private static Gen<JsonObject> Operation() =>
        Gen.OneOf(CustomField(), BaseField(), Label(), Order());

    private static Gen<JsonObject> CustomField() =>
        from type in Gen.Elements(SafeTypes)
        from required in Gen.Elements(true, false)
        select new JsonObject
        {
            ["op"] = "add",
            ["path"] = "/customFields/-",
            ["value"] = new JsonObject
            {
                ["name"] = "x_field",
                ["type"] = type,
                ["required"] = required,
                ["label"] = new JsonObject { ["en"] = "Field" },
            },
        };

    private static Gen<JsonObject> BaseField() =>
        from name in Gen.Elements(BaseFieldNames)
        from property in Gen.Elements("hidden", "filterable", "sortable")
        from value in Gen.Elements(true, false)
        select new JsonObject
        {
            ["op"] = "add",
            ["path"] = $"/baseFields/{name}",
            ["value"] = new JsonObject { [property] = value },
        };

    private static Gen<JsonObject> Label() =>
        from text in Gen.Elements("Client", "Customer", "Account")
        select new JsonObject
        {
            ["op"] = "add",
            ["path"] = "/label",
            ["value"] = new JsonObject { ["en"] = text },
        };

    private static Gen<JsonObject> Order() =>
        from names in Gen.Elements(Orders)
        select new JsonObject
        {
            ["op"] = "add",
            ["path"] = "/order",
            ["value"] = new JsonArray([.. names.Select(name => (JsonNode)name!)]),
        };
}

public sealed class OverlayMergeProperties
{
    private static readonly (string Name, string Type)[] BaseFields =
        new[] { "name", "taxId", "country", "email", "creditLimit" }
            .Select(name => (name, Type(name)))
            .ToArray();

    [Property(Arbitrary = [typeof(OverlayPatchGenerators)])]
    internal bool An_accepted_patch_leaves_every_base_field_with_its_base_type(OverlayPatch input)
    {
        var patch = JsonSerializer.Deserialize<JsonPatch>(input.Json)!;
        var guarded = PatchGuard.Check(JsonSerializer.SerializeToNode(patch));
        if (guarded.IsFailure)
        {
            // The generator only produces allow-listed shapes; if the guard refuses one, the allow-list and it disagree.
            return false;
        }

        var overlay = new JsonObject { ["baseFields"] = new JsonObject(), ["customFields"] = new JsonArray() };
        var applied = patch.Apply(overlay);
        if (!applied.IsSuccess || applied.Result is not JsonObject result)
        {
            return false;
        }

        var merged = OverlayMerger.Merge(Customer(), result, "customer");
        var fields = merged["fields"]!.AsArray().OfType<JsonObject>().ToList();

        return BaseFields.All(baseField => fields.Any(field =>
            field["name"]!.GetValue<string>() == baseField.Name
            && field["type"]!.GetValue<string>() == baseField.Type));
    }

    private static string Type(string name) => Customer()["fields"]!.AsArray()
        .OfType<JsonObject>()
        .Single(field => field["name"]!.GetValue<string>() == name)["type"]!
        .GetValue<string>();

    private static JsonObject Customer() => (JsonObject)JsonNode.Parse(MetadataValidator.ReadEmbedded("definitions/customer.json"))!;
}
