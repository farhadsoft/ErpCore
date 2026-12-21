using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace ErpCore.Modules.Metadata.Application;

/// <summary>
/// The entity definitions that ship with the product, embedded as <c>definitions/*.json</c>. They are the base every company's
/// overlay is merged over, never editable at runtime, and validated once at first use: an invalid embedded definition is a bug in
/// the build, not a tenant's mistake.
/// </summary>
internal sealed class BaseDefinitions
{
    private static readonly Lazy<IReadOnlyDictionary<string, BaseDefinition>> Loaded =
        new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    public static IReadOnlyDictionary<string, BaseDefinition> All => Loaded.Value;

    public static bool Exists(string name) => All.ContainsKey(name);

    /// <summary>The base definition of an entity, or <c>null</c> for a company's own entity.</summary>
    public static BaseDefinition? Find(string name) => All.GetValueOrDefault(name);

    private static Dictionary<string, BaseDefinition> Load()
    {
        var validator = new MetadataValidator();
        var definitions = new Dictionary<string, BaseDefinition>(StringComparer.Ordinal);
        foreach (var resource in MetadataValidator.DefinitionResourceNames())
        {
            var json = MetadataValidator.ReadEmbedded(resource);
            var node = JsonNode.Parse(json)
                ?? throw new InvalidOperationException($"Embedded definition '{resource}' is empty.");
            var validated = validator.Validate(node);
            if (validated.IsFailure)
            {
                throw new InvalidOperationException($"Embedded definition '{resource}' is invalid: {validated.Error!.Message}");
            }

            var name = node["name"]!.GetValue<string>();
            definitions[name] = new BaseDefinition(name, node, Hash(json));
        }

        if (definitions.Count == 0)
        {
            throw new InvalidOperationException("No embedded entity definition was found; the module's resources are missing.");
        }

        return definitions;
    }

    /// <summary>
    /// Short content hash of one embedded definition. It takes part in every metadata cache key, so a release that changes a base
    /// definition never serves a cached merge of the previous one.
    /// </summary>
    private static string Hash(string json) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)))[..16].ToLowerInvariant();
}

/// <summary>One embedded definition: its name, the parsed document (treat it as read-only, clone before changing) and its hash.</summary>
internal sealed record BaseDefinition(string Name, JsonNode Node, string Hash)
{
    /// <summary>The definition as a value a merge may change.</summary>
    public JsonObject Copy() => (JsonObject)Node.DeepClone();
}
