using System.Text.Json.Nodes;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Metadata.Contracts;

/// <summary>
/// Reads an entity's configuration for another module (the AI configuration assistant): the definition it runs on, the company's
/// active overlay and that overlay's version. Definitions only: no record is ever read through it. Every call runs under the
/// caller's company, so one company never sees another company's overlay.
/// </summary>
public interface IEntityConfigurationReader
{
    /// <summary>
    /// The effective definition, the active overlay and the version both came from. Fails with <c>metadata.entity_not_found</c> for an
    /// unknown entity and <c>metadata.tenant_required</c> outside a company.
    /// </summary>
    Task<Result<EntityConfiguration>> ReadAsync(string entity, CancellationToken cancellationToken);

    /// <summary>The entities the company may work with, with their labels: every base definition and the company's own entities.</summary>
    Task<IReadOnlyList<EntityListing>> ListAsync(CancellationToken cancellationToken);
}

/// <summary>
/// One entity's configuration. <c>Definition</c> is the base definition merged with <c>Overlay</c>; <c>Version</c> is the overlay
/// version both came from (<c>0</c>: the base definition alone) and the <c>baseVersion</c> a patch against <c>Overlay</c> must name.
/// The nodes are copies the caller may change.
/// </summary>
public sealed record EntityConfiguration(string Entity, JsonObject Definition, JsonObject Overlay, int Version);

/// <summary>One entity a company may work with: its name, its label by language and whether the company owns it.</summary>
public sealed record EntityListing(string Name, JsonNode Label, bool Custom);
