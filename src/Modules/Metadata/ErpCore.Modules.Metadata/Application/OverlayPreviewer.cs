using System.Text.Json;
using System.Text.Json.Nodes;
using ErpCore.Modules.Metadata.Contracts;
using ErpCore.SharedKernel;
using Json.Patch;

namespace ErpCore.Modules.Metadata.Application;

/// <summary>
/// <see cref="IOverlayPreviewer"/> over <see cref="OverlayChangeService.PreviewAsync"/>: the same pipeline the Studio's preview
/// endpoint runs, so a patch that previews here is checked exactly as an admin's would be. It reads, never writes.
/// </summary>
internal sealed class OverlayPreviewer(OverlayChangeService changes) : IOverlayPreviewer
{
    public async Task<Result<OverlayPreviewResult>> PreviewAsync(
        string entity,
        int baseVersion,
        JsonNode patch,
        CancellationToken cancellationToken)
    {
        JsonPatch? parsed;
        try
        {
            parsed = patch.Deserialize<JsonPatch>();
        }
        catch (JsonException exception)
        {
            return Result.Failure<OverlayPreviewResult>(new Error(
                "metadata.patch_not_allowed",
                $"The patch is not a valid JSON Patch: {exception.Message}"));
        }

        if (parsed is null)
        {
            return Result.Failure<OverlayPreviewResult>(new Error(
                "metadata.patch_not_allowed",
                "A patch is a JSON array of operations."));
        }

        var preview = await changes.PreviewAsync(entity, baseVersion, parsed, cancellationToken);
        return preview.IsSuccess
            ? Result.Success(new OverlayPreviewResult(preview.Value.Effective, preview.Value.Diff))
            : Result.Failure<OverlayPreviewResult>(preview.Error!);
    }
}
