using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;

namespace ErpCore.Modules.Metadata.Application;

/// <summary>
/// The problems of one record: one line for the error message, every message keyed by the pointer of the value that failed, and the
/// same failures as stable rules a client words in its own language.
/// </summary>
internal sealed record SchemaProblems(
    string Description,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Fields,
    IReadOnlyDictionary<string, IReadOnlyList<FieldRule>> Rules);

/// <summary>
/// One broken rule of one value, stable across server versions: <c>required</c>, <c>unknown_field</c>, <c>max_length</c> (with
/// <c>max</c>), <c>number_invalid</c> (with <c>precision</c>), <c>currency_invalid</c>, <c>date_invalid</c>, <c>type_invalid</c>,
/// <c>money_invalid</c>, <c>reference_invalid</c>, or <c>invalid</c> for anything else. The limit a rule names travels as data, so the
/// client never parses the server's English.
/// </summary>
internal sealed record FieldRule(string Rule, int? Max = null, int? Precision = null)
{
    /// <summary>The wire shape: the rule and only the parameters it has.</summary>
    public IReadOnlyDictionary<string, object?> ToWire()
    {
        var wire = new Dictionary<string, object?>(StringComparer.Ordinal) { ["rule"] = Rule };
        if (Max is { } max)
        {
            wire["max"] = max;
        }

        if (Precision is { } precision)
        {
            wire["precision"] = precision;
        }

        return wire;
    }

    /// <summary>Every rule keyed by its pointer, ready for a problem's <c>fieldRules</c> extension.</summary>
    public static IReadOnlyDictionary<string, object?> Wire(IReadOnlyDictionary<string, IReadOnlyList<FieldRule>> rules) =>
        rules.ToDictionary(
            pair => pair.Key,
            pair => (object?)pair.Value.Select(rule => rule.ToWire()).ToList(),
            StringComparer.Ordinal);
}

/// <summary>
/// The JSON Schema a record of one entity must satisfy, generated from its effective definition: only the fields in force (an archived
/// field is out), no key the definition does not know, and every value carried as the definition says. Numbers and money are strings
/// by pattern, never JSON numbers, so a value cannot lose digits on the way through a double. A <c>date</c> is checked as a real
/// <c>yyyy-MM-dd</c> date, not just as text.
/// </summary>
internal static class RecordSchemaBuilder
{
    private const int DefaultStringLength = 200;

    private const int DefaultTextLength = 10_000;

    internal const int DefaultNumberPrecision = 6;

    private const int DefaultMoneyPrecision = 2;

    private static readonly EvaluationOptions Options = new()
    {
        OutputFormat = OutputFormat.List,
        RequireFormatValidation = true,
    };

    public static JsonObject Document(JsonObject definition)
    {
        var properties = new JsonObject();
        foreach (var field in Active(definition))
        {
            var fragment = Fragment(field);
            if (field["autoCode"]?.GetValue<bool>() == true)
            {
                fragment["autoCode"] = true;
            }

            properties[field["name"]!.GetValue<string>()] = fragment;
        }

        var required = Required(definition);
        var document = new JsonObject
        {
            ["$schema"] = "https://json-schema.org/draft/2020-12/schema",
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["properties"] = properties,
        };

        if (required.Count > 0)
        {
            document["required"] = new JsonArray([.. required.Select(name => (JsonNode)name)]);
        }

        return document;
    }

    public static JsonSchema Build(JsonObject definition) =>
        JsonSchema.FromText(
            Document(definition).ToJsonString(),
            new BuildOptions { Dialect = Dialect.Draft202012, SchemaRegistry = new() });

    /// <summary>
    /// The schema problems of one record, formatted like every other metadata validation (<c>/pointer: keyword message</c>, joined by
    /// <c>; </c>), and every message keyed by the JSON Pointer of the value that failed so a caller can put it beside its own input;
    /// null when the record is valid. The evaluator reports a <c>required</c> keyword on the object that misses the property, so those
    /// messages are keyed by the missing name itself.
    /// </summary>
    public static SchemaProblems? Problems(JsonSchema schema, JsonObject definition, JsonObject data)
    {
        using var instance = JsonDocument.Parse(data.ToJsonString());
        var results = schema.Evaluate(instance.RootElement, Options);
        if (results.IsValid)
        {
            return null;
        }

        var problems = new List<(string Pointer, string Message, FieldRule Rule)>();
        Collect(results, Required(definition), data, ActiveByName(definition), problems);

        var fields = problems
            .GroupBy(problem => problem.Pointer, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<string>)[.. group.Select(problem => problem.Message)],
                StringComparer.Ordinal);

        var rules = problems
            .GroupBy(problem => problem.Pointer, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<FieldRule>)[.. group.Select(problem => problem.Rule).Distinct()],
                StringComparer.Ordinal);

        return new SchemaProblems(
            string.Join("; ", problems.Select(problem => $"{problem.Pointer}: {problem.Message}")),
            fields,
            rules);
    }

    /// <summary>What a value of <paramref name="field"/> must look like; a filter value is checked against exactly this.</summary>
    public static JsonObject Fragment(JsonObject field)
    {
        var type = field["type"]!.GetValue<string>();
        var precision = field["precision"]?.GetValue<int>();
        return type switch
        {
            "string" => new JsonObject
            {
                ["type"] = "string",
                ["maxLength"] = field["maxLength"]?.GetValue<int>() ?? DefaultStringLength,
            },
            "text" => new JsonObject
            {
                ["type"] = "string",
                ["maxLength"] = field["maxLength"]?.GetValue<int>() ?? DefaultTextLength,
            },
            "number" => new JsonObject
            {
                ["type"] = "string",
                ["pattern"] = DecimalPattern(precision ?? DefaultNumberPrecision),
            },
            "money" => new JsonObject
            {
                ["type"] = "object",
                ["required"] = new JsonArray("amount", "currency"),
                ["additionalProperties"] = false,
                ["properties"] = new JsonObject
                {
                    ["amount"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["pattern"] = DecimalPattern(precision ?? DefaultMoneyPrecision),
                    },
                    ["currency"] = new JsonObject { ["type"] = "string", ["pattern"] = "^[A-Z]{3}$" },
                },
            },
            "date" => new JsonObject { ["type"] = "string", ["format"] = "date" },
            "boolean" => new JsonObject { ["type"] = "boolean" },
            "enum" => new JsonObject
            {
                ["enum"] = new JsonArray(
                    [.. (field["options"]?.AsArray() ?? []).OfType<JsonObject>()
                        .Select(option => (JsonNode)option["value"]!.GetValue<string>())]),
            },
            "reference" => new JsonObject { ["type"] = "string", ["format"] = "uuid" },
            _ => throw new InvalidOperationException($"'{type}' is not a field type the definition schema allows."),
        };
    }

    /// <summary>The problems of one value under one fragment; null when it fits. Used for filter values.</summary>
    public static string? ValueProblems(JsonObject fragment, JsonNode? value)
    {
        var schema = JsonSchema.FromText(
            fragment.ToJsonString(),
            new BuildOptions { Dialect = Dialect.Draft202012, SchemaRegistry = new() });

        using var instance = JsonDocument.Parse(value?.ToJsonString() ?? "null");
        var results = schema.Evaluate(instance.RootElement, Options);
        return results.IsValid ? null : MetadataValidator.Describe(results);
    }

    /// <summary>A decimal carried as text: up to 18 integer digits and the field's precision after the point, no exponent, no separator.</summary>
    private static string DecimalPattern(int precision) =>
        precision <= 0 ? @"^-?\d{1,18}$" : $@"^-?\d{{1,18}}(\.\d{{1,{precision}}})?$";

    /// <summary>The fields in force: an archived field is out of the schema, so its stored values are not writable.</summary>
    private static List<JsonObject> Active(JsonObject definition) =>
        [.. (definition["fields"]?.AsArray().OfType<JsonObject>() ?? [])
            .Where(field => field["archived"]?.GetValue<bool>() != true)];

    /// <summary>The names of the fields in force a record must carry.</summary>
    private static List<string> Required(JsonObject definition) =>
        [.. Active(definition)
            .Where(field => field["required"]?.GetValue<bool>() == true)
            .Select(field => field["name"]!.GetValue<string>())];

    private static void Collect(
        EvaluationResults node,
        IReadOnlyList<string> required,
        JsonObject data,
        IReadOnlyDictionary<string, JsonObject> fields,
        List<(string Pointer, string Message, FieldRule Rule)> problems)
    {
        foreach (var (keyword, message) in node.Errors ?? [])
        {
            var pointer = node.InstanceLocation.ToString();
            if (keyword == "required" && pointer.Length == 0)
            {
                foreach (var name in required.Where(name => !data.ContainsKey(name)))
                {
                    problems.Add(($"/{name}", "required", new FieldRule("required")));
                }

                continue;
            }

            problems.Add((pointer, $"{keyword} {message}", RuleOf(keyword, pointer, fields)));
        }

        foreach (var detail in node.Details ?? [])
        {
            Collect(detail, required, data, fields, problems);
        }
    }

    /// <summary>The stable rule behind one evaluator error, with the limit the field's own definition sets.</summary>
    private static FieldRule RuleOf(string keyword, string pointer, IReadOnlyDictionary<string, JsonObject> fields)
    {
        var segments = pointer.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || !fields.TryGetValue(segments[0], out var field))
        {
            return new FieldRule(segments.Length == 0 ? "invalid" : "unknown_field");
        }

        var type = field["type"]!.GetValue<string>();
        var fragment = Fragment(field);
        return keyword switch
        {
            "maxLength" => new FieldRule("max_length", Max: fragment["maxLength"]?.GetValue<int>()),
            "pattern" when segments is [_, "currency"] => new FieldRule("currency_invalid"),
            "pattern" when type is "number" or "money" =>
                new FieldRule("number_invalid", Precision: field["precision"]?.GetValue<int>()
                    ?? (type == "money" ? DefaultMoneyPrecision : DefaultNumberPrecision)),
            "format" when type == "date" => new FieldRule("date_invalid"),
            "format" when type == "reference" => new FieldRule("reference_invalid"),
            "type" => new FieldRule("type_invalid"),
            "required" or "additionalProperties" or "false" when type == "money" => new FieldRule("money_invalid"),
            _ => new FieldRule("invalid"),
        };
    }

    private static Dictionary<string, JsonObject> ActiveByName(JsonObject definition) =>
        Active(definition).ToDictionary(field => field["name"]!.GetValue<string>(), StringComparer.Ordinal);
}
