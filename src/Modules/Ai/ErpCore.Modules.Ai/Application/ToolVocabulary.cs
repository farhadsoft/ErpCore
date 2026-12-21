using System.Text.Json.Nodes;

namespace ErpCore.Modules.Ai.Application;

/// <summary>One tool the model may call: its name, what it is for, and the JSON Schema of its arguments.</summary>
internal sealed record ToolDefinition(string Name, string Description, JsonObject Parameters)
{
    /// <summary>The argument names the schema declares; any other argument is refused.</summary>
    public IReadOnlySet<string> ParameterNames { get; } =
        ((JsonObject)Parameters["properties"]!).Select(property => property.Key).ToHashSet(StringComparer.Ordinal);

    /// <summary>The argument names the schema requires.</summary>
    public IReadOnlySet<string> RequiredNames { get; } =
        (Parameters["required"] as JsonArray ?? []).Select(name => name!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
}

/// <summary>
/// The whole vocabulary the model can answer with (Design 2): six tools, each of which only appends to an in-memory patch.
/// There is no tool to remove anything, to touch <c>source</c>, to give a raw path or value, to read records, to call a URL or to run
/// code. The schemas are what the model is shown; <see cref="PatchCompiler"/> checks every argument again and does not trust them.
/// </summary>
internal static class ToolVocabulary
{
    public const string AddCustomField = "add_custom_field";
    public const string ChangeCustomField = "change_custom_field";
    public const string ConfigureBaseField = "configure_base_field";
    public const string SetEntityLabel = "set_entity_label";
    public const string SetFieldOrder = "set_field_order";
    public const string SetFormLayout = "set_form_layout";

    /// <summary>The field types the overlay schema allows. There is no floating-point type: amounts are <c>number</c> or <c>money</c>.</summary>
    public static readonly IReadOnlyList<string> FieldTypes = ["string", "text", "number", "money", "date", "boolean", "reference", "enum"];

    public static IReadOnlyList<ToolDefinition> All { get; } =
    [
        new(
            AddCustomField,
            "Add one new custom field to the entity. The name starts with x_ and uses lower-case words joined by underscores.",
            Schema(
                ["name", "type", "label"],
                ("name", Text("x_ followed by lower-case words joined by underscores, at most 50 characters.")),
                ("type", Enum(FieldTypes, "The field type. Amounts are number or money; there is no floating-point type.")),
                ("label", Label()),
                ("required", Flag("Whether a record must have a value.")),
                ("maxLength", Integer("Maximum length of a string or text value.")),
                ("precision", Integer("Decimal places of a number value, 0 to 18. A money value always has 2.")),
                ("reference", Text("For type reference: the name of the entity the field points to.")),
                ("options", Options()),
                ("filterable", Flag("Whether lists can filter by the field.")),
                ("sortable", Flag("Whether lists can sort by the field.")),
                ("hidden", Flag("Whether the field is hidden from forms and lists.")),
                ("personal", Flag("Whether the field holds personal data.")))),
        new(
            ChangeCustomField,
            "Change an existing custom field, found by its name. A field can be archived but never removed, and a personal field stays personal.",
            Schema(
                ["name"],
                ("name", Text("The name of an existing custom field.")),
                ("label", Label()),
                ("hidden", Flag("Whether the field is hidden from forms and lists.")),
                ("archived", Flag("Archive the field (its stored values stay readable).")),
                ("filterable", Flag("Whether lists can filter by the field.")),
                ("sortable", Flag("Whether lists can sort by the field.")),
                ("required", Flag("Whether a record must have a value.")),
                ("options", Options()),
                ("personal", Flag("Only true is accepted: a field can become personal data, never stop being it.")))),
        new(
            ConfigureBaseField,
            "Change how one of the entity's built-in fields is presented.",
            Schema(
                ["name"],
                ("name", Text("The name of a built-in field of the entity.")),
                ("label", Label()),
                ("hidden", Flag("Whether the field is hidden from forms and lists.")),
                ("filterable", Flag("Whether lists can filter by the field.")),
                ("sortable", Flag("Whether lists can sort by the field.")))),
        new(
            SetEntityLabel,
            "Rename the entity as people see it.",
            Schema(["label"], ("label", Label()))),
        new(
            SetFieldOrder,
            "Set the display order of fields. Listed fields come first in this order; the rest keep their order after them.",
            Schema(["fields"], ("fields", Names("Field names in display order.")))),
        new(
            SetFormLayout,
            "Replace the entity's form with these sections.",
            Schema(
                ["layout"],
                ("layout", new JsonObject
                {
                    ["type"] = "array",
                    ["minItems"] = 1,
                    ["description"] = "Form sections in order.",
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["additionalProperties"] = false,
                        ["required"] = new JsonArray("fields"),
                        ["properties"] = new JsonObject
                        {
                            ["title"] = Label(),
                            ["fields"] = Names("Field names shown in this section, in order."),
                        },
                    },
                }))),
    ];

    public static ToolDefinition? Find(string name) =>
        All.FirstOrDefault(tool => string.Equals(tool.Name, name, StringComparison.Ordinal));

    private static JsonObject Schema(string[] required, params (string Name, JsonObject Schema)[] properties)
    {
        var props = new JsonObject();
        foreach (var (name, schema) in properties)
        {
            props[name] = schema;
        }

        return new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["required"] = new JsonArray([.. required.Select(name => (JsonNode)name)]),
            ["properties"] = props,
        };
    }

    private static JsonObject Text(string description) =>
        new() { ["type"] = "string", ["description"] = description };

    private static JsonObject Flag(string description) =>
        new() { ["type"] = "boolean", ["description"] = description };

    private static JsonObject Integer(string description) =>
        new() { ["type"] = "integer", ["description"] = description };

    private static JsonObject Enum(IEnumerable<string> values, string description) =>
        new()
        {
            ["type"] = "string",
            ["enum"] = new JsonArray([.. values.Select(value => (JsonNode)value)]),
            ["description"] = description,
        };

    private static JsonObject Label() =>
        new()
        {
            ["type"] = "object",
            ["description"] = "Language tag to plain text, for example {\"en\": \"VIN\", \"az\": \"VIN\"}. English (en) is required.",
            ["required"] = new JsonArray("en"),
            ["additionalProperties"] = new JsonObject { ["type"] = "string" },
        };

    private static JsonObject Names(string description) =>
        new()
        {
            ["type"] = "array",
            ["minItems"] = 1,
            ["items"] = new JsonObject { ["type"] = "string" },
            ["description"] = description,
        };

    private static JsonObject Options() =>
        new()
        {
            ["type"] = "array",
            ["minItems"] = 1,
            ["description"] = "For type enum: the allowed values, each with a label.",
            ["items"] = new JsonObject
            {
                ["type"] = "object",
                ["additionalProperties"] = false,
                ["required"] = new JsonArray("value", "label"),
                ["properties"] = new JsonObject
                {
                    ["value"] = new JsonObject { ["type"] = "string" },
                    ["label"] = Label(),
                },
            },
        };
}
