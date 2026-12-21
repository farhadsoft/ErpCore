using System.Text.Json;
using System.Text.Json.Nodes;
using ErpCore.Modules.Metadata.Contracts;
using ErpCore.SharedKernel;
using Json.Schema;

namespace ErpCore.Modules.Metadata.Application;

/// <summary>
/// JsonSchema.Net against the embedded <c>entity-definition.schema.json</c> and <c>entity-overlay.schema.json</c> (JSON Schema
/// 2020-12). The overlay schema references the definition schema's shared definitions by <c>$id</c>, so both are built into one
/// registry.
/// </summary>
internal sealed class MetadataValidator : IMetadataValidator
{
    public const string SchemaResourceName = "entity-definition.schema.json";

    public const string OverlaySchemaResourceName = "entity-overlay.schema.json";

    private static readonly EvaluationOptions Options = new()
    {
        OutputFormat = OutputFormat.List,
        // `date` is a format a record's value must really have: without this, format is only an annotation.
        RequireFormatValidation = true,
    };

    // Build once; evaluate many times. A private registry keeps parallel validators from registering the same $id twice.
    private static readonly Lazy<JsonSchema> Schema = new(() => Build(SchemaResourceName));

    private static readonly Lazy<JsonSchema> OverlaySchema = new(() => Build(OverlaySchemaResourceName));

    private readonly JsonSchema _schema = Schema.Value;

    private readonly JsonSchema _overlaySchema = OverlaySchema.Value;

    public Result Validate(JsonNode definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        return Evaluate(_schema, definition, "metadata.invalid_definition");
    }

    /// <summary>Validates one overlay document (the merged result of a JSON Patch, before it is stored).</summary>
    internal Result ValidateOverlay(JsonNode overlay) =>
        Evaluate(_overlaySchema, overlay, "metadata.invalid_overlay");

    /// <summary>Formats schema problems as <c>/path: keyword message</c>, the same shape both validate methods report.</summary>
    internal static string Describe(EvaluationResults results) => string.Join("; ", Problems(results));

    private static Result Evaluate(JsonSchema schema, JsonNode node, string code)
    {
        using var instance = JsonDocument.Parse(node.ToJsonString());
        var results = schema.Evaluate(instance.RootElement, Options);
        return results.IsValid
            ? Result.Success()
            : Result.Failure(new Error(code, Describe(results)));
    }

    private static JsonSchema Build(string resourceName)
    {
        var registry = new SchemaRegistry();
        var definition = JsonSchema.FromText(
            ReadEmbedded(SchemaResourceName),
            new BuildOptions { Dialect = Dialect.Draft202012, SchemaRegistry = registry });
        registry.Register(definition);

        return resourceName == SchemaResourceName
            ? definition
            : JsonSchema.FromText(
                ReadEmbedded(resourceName),
                new BuildOptions { Dialect = Dialect.Draft202012, SchemaRegistry = registry });
    }

    private static IEnumerable<string> Problems(EvaluationResults node) =>
        (node.Errors?.Select(error => $"{node.InstanceLocation}: {error.Key} {error.Value}") ?? [])
        .Concat((node.Details ?? []).SelectMany(Problems));

    /// <summary>Reads a JSON document embedded in this assembly (<c>definitions/customer.json</c>, <c>entity-overlay.schema.json</c>).</summary>
    internal static string ReadEmbedded(string resourceName)
    {
        var assembly = typeof(MetadataValidator).Assembly;
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{resourceName}' is missing from {assembly.GetName().Name}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>Every embedded entity definition, in resource-name order (<c>definitions/*.json</c>).</summary>
    internal static IEnumerable<string> DefinitionResourceNames() =>
        typeof(MetadataValidator).Assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith("definitions/", StringComparison.Ordinal) && name.EndsWith(".json", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);
}
