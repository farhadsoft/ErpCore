using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Metadata.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ai.Application;

/// <summary>
/// The verification step of Design 4: the Ai module checks the caller's permission itself, then runs the Studio's own preview
/// (guard, limits, schema, merge) on a compiled patch. <see cref="IOverlayPreviewer"/> checks no permission (the Studio endpoints
/// do), so code that takes it from DI must not reach it for a caller who could not open the Studio: without
/// <c>metadata.definitions.manage</c> in the current company (an active membership, a user and a company) the previewer is never
/// called and the answer is <c>ai.forbidden</c>. It writes nothing; there is no apply here.
/// </summary>
internal sealed class PatchVerifier(ITenantAccessResolver access, TenantContext tenant, IOverlayPreviewer previewer)
{
    public static readonly Error Forbidden =
        new("ai.forbidden", "You need permission to manage entity definitions in this company to use the configuration assistant.");

    public async Task<Result<OverlayPreviewResult>> VerifyAsync(
        string entity,
        int baseVersion,
        JsonNode patch,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entity);
        ArgumentNullException.ThrowIfNull(patch);

        if (!await AuthorizationSetup.HasPermissionAsync(access, tenant, MetadataPermissions.DefinitionsManage, cancellationToken))
        {
            return Result.Failure<OverlayPreviewResult>(Forbidden);
        }

        return await previewer.PreviewAsync(entity, baseVersion, patch, cancellationToken);
    }
}
