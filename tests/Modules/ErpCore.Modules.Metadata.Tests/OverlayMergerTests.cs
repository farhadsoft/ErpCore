using System.Text.Json.Nodes;
using ErpCore.Modules.Metadata.Application;

namespace ErpCore.Modules.Metadata.Tests;

/// <summary>
/// The allow-list in front of a definition change, and the merge behind it. Together they are the promise that an admin (or the AI
/// assistant) can present a definition differently and add fields, but can never change what an existing field means or take a base
/// field away.
/// </summary>
public sealed class OverlayMergerTests
{
    private static readonly string[] Refusals =
        ["metadata.patch_not_allowed", "metadata.remove_refused", "metadata.field_immutable"];

    private static readonly string[] BaseFieldNames = ["name", "kind", "taxId", "country", "email", "phone", "creditLimit"];

    [Theory]
    [InlineData("""[{ "op": "move", "from": "/label", "path": "/label" }]""")]
    [InlineData("""[{ "op": "copy", "from": "/label", "path": "/baseFields" }]""")]
    [InlineData("""[{ "op": "replace", "path": "/fields/0/type", "value": "number" }]""")]
    [InlineData("""[{ "op": "remove", "path": "/fields/0" }]""")]
    [InlineData("""[{ "op": "remove", "path": "/order/0" }]""")]
    [InlineData("""[{ "op": "replace", "path": "/baseFields/name/type", "value": "number" }]""")]
    [InlineData("""[{ "op": "replace", "path": "/customFields/0/name", "value": "x_other" }]""")]
    [InlineData("""[{ "op": "replace", "path": "/customFields/0/reference", "value": "customer" }]""")]
    [InlineData("""[{ "op": "remove", "path": "/customFields/0" }]""")]
    public void A_patch_that_reaches_outside_the_overlay_is_refused(string patch)
    {
        var result = PatchGuard.Check(JsonNode.Parse(patch));

        Assert.True(result.IsFailure);
        Assert.Contains(result.Error!.Code, Refusals);
    }

    [Fact]
    public void An_overlay_cannot_change_which_module_stores_the_entity()
    {
        var result = PatchGuard.Check(JsonNode.Parse("""[{ "op": "replace", "path": "/source/module", "value": "catalog" }]"""));

        Assert.Equal("metadata.source_immutable", result.Error?.Code);
    }

    [Fact]
    public void Archiving_a_field_is_how_a_company_takes_it_out_of_use()
    {
        var result = PatchGuard.Check(JsonNode.Parse("""[{ "op": "replace", "path": "/customFields/0/archived", "value": true }]"""));

        Assert.True(result.IsSuccess, result.Error?.Message);
    }

    [Fact]
    public void A_refusal_names_the_operation_and_the_path()
    {
        var result = PatchGuard.Check(JsonNode.Parse("""[{ "op": "move", "from": "/label", "path": "/label" }]"""));

        Assert.Contains("move", result.Error!.Message, StringComparison.Ordinal);
        Assert.Contains("/label", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_patch_over_the_operation_limit_is_refused()
    {
        var operations = new JsonArray();
        for (var index = 0; index <= PatchGuard.MaxOperations; index++)
        {
            operations.Add(new JsonObject { ["op"] = "replace", ["path"] = "/label", ["value"] = new JsonObject { ["en"] = "x" } });
        }

        var result = PatchGuard.Check(operations);

        Assert.Equal("metadata.limit_exceeded", result.Error?.Code);
    }

    [Fact]
    public void A_test_operation_may_look_anywhere()
    {
        var result = PatchGuard.Check(JsonNode.Parse("""[{ "op": "test", "path": "/fields/0/type", "value": "string" }]"""));

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void A_label_hide_and_order_change_lands_in_the_effective_definition()
    {
        var overlay = new JsonObject
        {
            ["label"] = new JsonObject { ["en"] = "Client" },
            ["baseFields"] = new JsonObject
            {
                ["taxId"] = new JsonObject { ["hidden"] = true },
                ["email"] = new JsonObject { ["label"] = new JsonObject { ["en"] = "Mail" } },
            },
            ["order"] = new JsonArray("creditLimit", "name"),
        };

        var merged = OverlayMerger.Merge(Customer(), overlay, "customer");
        var fields = merged["fields"]!.AsArray().OfType<JsonObject>().ToList();

        Assert.Equal("Client", merged["label"]!["en"]!.GetValue<string>());
        Assert.True(fields.Single(field => Name(field) == "taxId")["hidden"]!.GetValue<bool>());
        Assert.Equal("Mail", fields.Single(field => Name(field) == "email")["label"]!["en"]!.GetValue<string>());

        // Listed names first in their order, then the unlisted ones in their base order.
        Assert.Equal(["creditLimit", "name", "kind", "taxId", "country", "email", "phone", "isActive", "group"], fields.Select(Name));
    }

    [Fact]
    public void A_custom_field_is_appended_and_a_type_change_does_not_touch_the_base_fields()
    {
        var overlay = JsonObject.Parse(
            """
            {
              "customFields": [
                { "name": "x_discount_percent", "type": "number", "label": { "en": "Discount, %" }, "precision": 2 }
              ]
            }
            """)!.AsObject();

        var merged = OverlayMerger.Merge(Customer(), overlay, "customer");
        var fields = merged["fields"]!.AsArray().OfType<JsonObject>().ToList();

        Assert.Equal(10, fields.Count);
        Assert.Equal("number", fields.Single(field => Name(field) == "x_discount_percent")["type"]!.GetValue<string>());
        foreach (var baseName in BaseFieldNames)
        {
            Assert.Equal(BaseType(baseName), fields.Single(field => Name(field) == baseName)["type"]!.GetValue<string>());
        }
    }

    [Fact]
    public void A_base_field_override_cannot_change_a_type_even_when_the_merger_is_called_directly()
    {
        // The guard refuses this path; the merger must not be a second way in either.
        var overlay = JsonObject.Parse("""{ "baseFields": { "name": { "type": "number", "hidden": true } } }""")!.AsObject();

        var merged = OverlayMerger.Merge(Customer(), overlay, "customer");
        var name = merged["fields"]!.AsArray().OfType<JsonObject>().Single(field => Name(field) == "name");

        Assert.Equal("string", name["type"]!.GetValue<string>());
        Assert.True(name["hidden"]!.GetValue<bool>());
    }

    [Fact]
    public void A_company_entity_is_built_from_its_overlay_alone()
    {
        var overlay = new JsonObject
        {
            ["label"] = new JsonObject { ["en"] = "Project" },
            ["customFields"] = new JsonArray(new JsonObject
            {
                ["name"] = "x_code",
                ["type"] = "string",
                ["label"] = new JsonObject { ["en"] = "Code" },
            }),
        };

        var merged = OverlayMerger.Merge(null, overlay, "x_project");

        Assert.Equal("x_project", merged["name"]!.GetValue<string>());
        Assert.Equal("Project", merged["label"]!["en"]!.GetValue<string>());
        Assert.Single(merged["fields"]!.AsArray());
    }

    [Fact]
    public void An_overlay_form_replaces_the_base_form_entirely()
    {
        var overlay = new JsonObject
        {
            ["form"] = new JsonObject
            {
                ["layout"] = new JsonArray(new JsonObject
                {
                    ["fields"] = new JsonArray("name"),
                }),
            },
        };

        var merged = OverlayMerger.Merge(Customer(), overlay, "customer");
        var layout = merged["form"]!["layout"]!.AsArray();

        Assert.Single(layout);
        Assert.Equal(["name"], layout[0]!["fields"]!.AsArray().Select(field => field!.GetValue<string>()));
    }

    private static JsonObject Customer() => (JsonObject)JsonNode.Parse(MetadataValidator.ReadEmbedded("definitions/customer.json"))!;

    private static string Name(JsonObject field) => field["name"]!.GetValue<string>();

    private static string BaseType(string name) => Customer()["fields"]!.AsArray()
        .OfType<JsonObject>()
        .Single(field => Name(field) == name)["type"]!
        .GetValue<string>();
}
