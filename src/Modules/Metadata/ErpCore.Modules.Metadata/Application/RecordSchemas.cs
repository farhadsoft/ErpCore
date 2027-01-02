using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Metadata.Application.Import;
using ErpCore.SharedKernel;
using Json.Schema;
using Microsoft.Extensions.Caching.Hybrid;

namespace ErpCore.Modules.Metadata.Application;

/// <summary>
/// The generated record schema of an entity, cached twice on purpose: the schema text in <see cref="HybridCache"/> (so every instance
/// shares it, and the base-definition hash in the key keeps a release from serving the previous one) and the parsed
/// <see cref="JsonSchema"/> in this process, because evaluating a schema needs the object, not its text.
/// </summary>
internal sealed class RecordSchemas(EffectiveDefinitions definitions, HybridCache cache, ITenantContext tenant)
{
    // ponytail: one entry per (tenant, entity, version, base definition); a company's few entities keep this tiny. Add an LRU against the
    // key count if a deployment ever carries thousands of tenants in one process.
    private static readonly ConcurrentDictionary<string, JsonSchema> Parsed = new(StringComparer.Ordinal);

    public async Task<Result<RecordSchema>> GetAsync(string entity, CancellationToken cancellationToken)
    {
        var effective = await definitions.GetAsync(entity, cancellationToken);
        if (effective.IsFailure)
        {
            return Result.Failure<RecordSchema>(effective.Error!);
        }

        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<RecordSchema>(new Error("metadata.tenant_required", "Metadata is read inside a company."));
        }

        var definition = effective.Value;
        var key = MetadataCacheKeys.Schema(tenantId.Value, entity, definition.Version, definition.BaseHash);
        var json = await cache.GetOrCreateAsync(
            key,
            _ => ValueTask.FromResult(RecordSchemaBuilder.Document(definition.Definition).ToJsonString()),
            cancellationToken: cancellationToken);

        var schema = Parsed.GetOrAdd(
            key,
            _ => JsonSchema.FromText(json, new BuildOptions { Dialect = Dialect.Draft202012, SchemaRegistry = new() }));

        return Result.Success(new RecordSchema(schema, definition.Definition, json, definition.Version, key));
    }

    /// <summary>The schema the rows of a file must satisfy: the entity's own, plus the fields only a file has or has to fill.</summary>
    public async Task<Result<RecordSchema>> GetForImportAsync(ImportProfile profile, CancellationToken cancellationToken)
    {
        var read = await GetAsync(profile.Entity, cancellationToken);
        if (read.IsFailure || (profile.Needed.Count == 0 && profile.FileOnly.Count == 0))
        {
            return read;
        }

        var definition = profile.Require(read.Value.Definition);
        return Result.Success(read.Value with
        {
            Definition = definition,
            // Every saved row of a file asks for it, so it is kept like the entity's own.
            Schema = Parsed.GetOrAdd($"{read.Value.Key}/import", _ => RecordSchemaBuilder.Build(definition)),
            Json = RecordSchemaBuilder.Document(definition).ToJsonString(),
        });
    }
}

/// <summary>A record schema, the definition it was generated from (which names the personal and active fields), its JSON text and its cache key.</summary>
internal sealed record RecordSchema(JsonSchema Schema, JsonObject Definition, string Json, int Version, string Key);
