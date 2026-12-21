using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.SharedKernel;
using Microsoft.Extensions.Caching.Hybrid;

namespace ErpCore.Modules.Metadata.Application;

/// <summary>
/// The definition an entity runs on right now: its base definition (when it has one) merged with the active overlay. Cached by
/// tenant, entity, active version and base-definition hash, all of which are immutable, so a cache entry never goes stale; the head
/// lookup that names the active version is always live.
/// </summary>
internal sealed class EffectiveDefinitions(IOverlayStore store, HybridCache cache, ITenantContext tenant)
{
    public async Task<Result<EffectiveDefinition>> GetAsync(string entity, CancellationToken cancellationToken)
    {
        if (!EntityNames.IsKnown(entity))
        {
            return NotFound(entity);
        }

        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<EffectiveDefinition>(new Error("metadata.tenant_required", "Metadata is read inside a company."));
        }

        var snapshot = await store.ReadAsync(entity, cancellationToken);
        var baseDefinition = BaseDefinitions.Find(entity);
        var key = MetadataCacheKeys.Effective(
            tenantId.Value,
            entity,
            snapshot.ActiveVersion,
            baseDefinition?.Hash ?? "none");

        var json = await cache.GetOrCreateAsync(
            key,
            _ => ValueTask.FromResult(Merge(entity, baseDefinition, snapshot.Document)),
            cancellationToken: cancellationToken);

        return Result.Success(new EffectiveDefinition(
            (JsonObject)JsonNode.Parse(json)!,
            snapshot.ActiveVersion,
            baseDefinition?.Hash ?? "none"));
    }

    private static string Merge(string entity, BaseDefinition? baseDefinition, string document)
    {
        var overlay = JsonNode.Parse(document) as JsonObject ?? [];
        return OverlayMerger.Merge(baseDefinition?.Copy(), overlay, entity).ToJsonString();
    }

    internal static Result<EffectiveDefinition> NotFound(string entity) =>
        Result.Failure<EffectiveDefinition>(new Error("metadata.entity_not_found", $"No entity is named '{entity}'."));

    /// <summary>
    /// The entities a company may work with: every base definition, plus the company's own entities that have an active overlay.
    /// A company entity that rolled its last version back keeps its history but is not listed, exactly as a base entity with no
    /// overlay is listed without one.
    /// </summary>
    public async Task<IReadOnlyList<EntitySummary>> ListAsync(CancellationToken cancellationToken)
    {
        var entities = BaseDefinitions.All.Values
            .OrderBy(definition => definition.Name, StringComparer.Ordinal)
            .Select(definition => new EntitySummary(
                definition.Name,
                definition.Node["label"]?.DeepClone() ?? new JsonObject { ["en"] = definition.Name },
                false))
            .ToList();

        var custom = await store.ActiveCustomEntitiesAsync(cancellationToken);
        foreach (var name in custom.Order(StringComparer.Ordinal))
        {
            var snapshot = await store.ReadAsync(name, cancellationToken);
            var label = (JsonNode.Parse(snapshot.Document) as JsonObject)?["label"]?.DeepClone()
                ?? new JsonObject { ["en"] = name };
            entities.Add(new EntitySummary(name, label, true));
        }

        return entities;
    }
}

/// <summary>
/// An effective definition, the overlay version it came from (<c>0</c>: the base definition alone) and the hash of the base definition
/// it was merged over. Both take part in every cache key derived from it.
/// </summary>
internal sealed record EffectiveDefinition(JsonObject Definition, int Version, string BaseHash);

/// <summary>One row of the entity list: its name, its label and whether the company owns it.</summary>
internal sealed record EntitySummary(string Name, JsonNode Label, bool Custom);
