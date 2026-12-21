using System.Text.Json.Nodes;
using ErpCore.Modules.Metadata.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Metadata.Application;

/// <summary>
/// <see cref="IEntityConfigurationReader"/> over the same reads the Studio endpoints use, under the ambient company. The effective
/// definition and the overlay are two reads; when an apply lands between them the pair is read once more, and a second mismatch is
/// <c>metadata.overlay_stale</c>, so a caller never gets a definition and an overlay of different versions.
/// </summary>
internal sealed class EntityConfigurationReader(EffectiveDefinitions definitions, OverlayChangeService changes)
    : IEntityConfigurationReader
{
    private static readonly Error StaleError =
        new("metadata.overlay_stale", "The definition changed while it was read; read it again.");

    public async Task<Result<EntityConfiguration>> ReadAsync(string entity, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var effective = await definitions.GetAsync(entity, cancellationToken);
            if (effective.IsFailure)
            {
                return Result.Failure<EntityConfiguration>(effective.Error!);
            }

            var overlay = await changes.OverlayAsync(entity, cancellationToken);
            if (overlay.IsFailure)
            {
                return Result.Failure<EntityConfiguration>(overlay.Error!);
            }

            if (overlay.Value.Version == effective.Value.Version)
            {
                return Result.Success(new EntityConfiguration(
                    entity,
                    (JsonObject)effective.Value.Definition.DeepClone(),
                    (JsonObject)overlay.Value.Overlay.DeepClone(),
                    effective.Value.Version));
            }
        }

        return Result.Failure<EntityConfiguration>(StaleError);
    }

    public async Task<IReadOnlyList<EntityListing>> ListAsync(CancellationToken cancellationToken) =>
        (await definitions.ListAsync(cancellationToken))
            .Select(summary => new EntityListing(summary.Name, summary.Label.DeepClone(), summary.Custom))
            .ToList();
}
