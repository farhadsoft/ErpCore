using System.Text.Json.Nodes;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Metadata.Contracts;

/// <summary>
/// Previews a JSON Patch against an entity's active overlay through the Studio's own pipeline (the patch guard, the overlay schema,
/// the limits, field permanence and the validation of the merged definition) and writes nothing. Runs under the caller's company.
/// There is deliberately no apply here: a change is applied only by an admin through the Studio's apply endpoint.
/// </summary>
public interface IOverlayPreviewer
{
    /// <summary>
    /// The effective definition the patch would produce and the diff from today's overlay, or the pipeline's error: for example
    /// <c>metadata.patch_not_allowed</c> for a path outside the overlay vocabulary, <c>metadata.source_immutable</c> for
    /// a change to <c>source</c>, <c>metadata.overlay_stale</c> when
    /// <paramref name="baseVersion"/> is not the active version, or a schema error for an invalid result.
    /// </summary>
    Task<Result<OverlayPreviewResult>> PreviewAsync(
        string entity,
        int baseVersion,
        JsonNode patch,
        CancellationToken cancellationToken);
}

/// <summary>What a patch would produce: the effective definition, and the JSON Patch from today's overlay to the previewed one.</summary>
public sealed record OverlayPreviewResult(JsonObject Effective, JsonNode Diff);
