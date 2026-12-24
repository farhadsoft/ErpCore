using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Http;
using ErpCore.Modules.Metadata.Application;
using ErpCore.Modules.Metadata.Contracts;
using Json.Patch;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Metadata.Endpoints;

/// <summary>
/// The definition endpoints: what the generic UI renders, and the overlay the Studio edits. A change is always a JSON Patch against
/// the active overlay, previewed first, then applied as the next version; a rollback only names an older version.
/// </summary>
internal static class EntityDefinitionEndpoints
{
    /// <summary>An overlay body carries one patch; 300 kB leaves room for the 256 kB limit plus its operations.</summary>
    private const long BodyLimit = 300_000;

    public static RouteGroupBuilder MapEntityDefinitions(this RouteGroupBuilder group)
    {
        group.MapGet("/entities", async (EffectiveDefinitions definitions, CancellationToken cancellationToken) =>
                Results.Ok(await definitions.ListAsync(cancellationToken)))
            .RequirePermission(MetadataPermissions.DefinitionsRead)
            .WithSummary("Lists the entities a company may work with")
            .WithDescription("Every base definition that ships with the product, plus the company's own entities that have an active overlay.");

        group.MapGet("/entities/{name}", async (
                string name,
                EffectiveDefinitions definitions,
                RecordService records,
                HttpContext context,
                CancellationToken cancellationToken) =>
            {
                var result = await definitions.GetAsync(name, cancellationToken);
                if (result.IsFailure)
                {
                    return MetadataProblems.Failure(result.Error!);
                }

                // The ETag names the overlay version, which a change of the overlay moves. The company's code rule does not move it.
                context.Response.Headers.ETag = $"\"{result.Value.Version}\"";
                await records.ApplyCodeRuleAsync(name, result.Value.Definition, cancellationToken);
                return Results.Text(result.Value.Definition.ToJsonString(), "application/json");
            })
            .RequirePermission(MetadataPermissions.DefinitionsRead)
            .WithSummary("Returns an entity's effective definition")
            .WithDescription("The base definition merged with the company's active overlay. The ETag header carries the overlay version. The field `code` of an entity with a code rule is `required` when the rule is off, and carries `autoCode: true` when it is on: a new record without a code then gets the next one.");

        group.MapGet("/entities/{name}/overlay", async (
                string name,
                OverlayChangeService changes,
                CancellationToken cancellationToken) =>
            {
                var result = await changes.OverlayAsync(name, cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(new { version = result.Value.Version, overlay = result.Value.Overlay })
                    : MetadataProblems.Failure(result.Error!);
            })
            .RequirePermission(MetadataPermissions.DefinitionsManage);

        group.MapGet("/entities/{name}/versions", async (
                string name,
                OverlayChangeService changes,
                CancellationToken cancellationToken) =>
            {
                var result = await changes.VersionsAsync(name, cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(new { activeVersion = result.Value.ActiveVersion, versions = result.Value.Versions })
                    : MetadataProblems.Failure(result.Error!);
            })
            .RequirePermission(MetadataPermissions.DefinitionsManage);

        group.MapPost("/entities/{name}/overlay/preview", async (
                string name,
                OverlayRequest request,
                OverlayChangeService changes,
                CancellationToken cancellationToken) =>
            {
                var result = await changes.PreviewAsync(name, request.BaseVersion, request.Patch, cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(new { effective = result.Value.Effective, diff = result.Value.Diff })
                    : MetadataProblems.Failure(result.Error!);
            })
            .LimitBody(BodyLimit, MetadataProblems.Failure)
            .RequirePermission(MetadataPermissions.DefinitionsManage)
            .WithSummary("Shows what an overlay patch would change")
            .WithDescription("Applies the patch without storing it and returns the effective definition plus the diff from today's overlay.");

        group.MapPost("/entities/{name}/overlay", async (
                string name,
                OverlayRequest request,
                OverlayChangeService changes,
                CancellationToken cancellationToken) =>
            {
                var result = await changes.ApplyAsync(name, request.BaseVersion, request.Patch, cancellationToken);
                return result.IsSuccess
                    ? Results.Created($"/api/metadata/entities/{name}/overlay", new { version = result.Value })
                    : MetadataProblems.Failure(result.Error!);
            })
            .LimitBody(BodyLimit, MetadataProblems.Failure)
            .RequirePermission(MetadataPermissions.DefinitionsManage)
            .WithSummary("Applies an overlay patch as a new version")
            .WithDescription("`baseVersion` must be the active version; a caller that lost against another writer gets 409 metadata.overlay_stale.");

        group.MapPost("/entities/{name}/overlay/rollback", async (
                string name,
                RollbackRequest request,
                OverlayChangeService changes,
                CancellationToken cancellationToken) =>
            {
                var result = await changes.RollbackAsync(name, request.BaseVersion, request.ToVersion, cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(new { activeVersion = result.Value })
                    : MetadataProblems.Failure(result.Error!);
            })
            .LimitBody(BodyLimit, MetadataProblems.Failure)
            .RequirePermission(MetadataPermissions.DefinitionsManage)
            .WithSummary("Activates an earlier overlay version")
            .WithDescription("`toVersion` 0 activates the base definition. Nothing is deleted: every version stays in the history.");

        group.MapGet("/entities/{name}/schema", async (
                string name,
                RecordSchemas schemas,
                RecordService records,
                CancellationToken cancellationToken) =>
            {
                var result = await schemas.GetAsync(name, cancellationToken);
                if (result.IsFailure)
                {
                    return MetadataProblems.Failure(result.Error!);
                }

                var json = await records.ApplyCodeRuleAsync(name, result.Value.Definition, cancellationToken)
                    ? RecordSchemaBuilder.Document(result.Value.Definition).ToJsonString()
                    : result.Value.Json;
                return Results.Text(json, "application/json");
            })
            .RequirePermission(MetadataPermissions.DefinitionsRead)
            .WithSummary("Returns the JSON Schema a record of the entity must satisfy")
            .WithDescription("Generated from the effective definition: the fields in force, no other key, and every value as the definition carries it. `code` is required, or carries `autoCode: true`, as the company's code rule says.");

        return group;
    }

    /// <summary>An overlay change: the version the caller edited from, and the JSON Patch to apply to the active overlay.</summary>
    internal sealed record OverlayRequest(int BaseVersion, JsonPatch Patch);

    /// <summary>A rollback: the version the caller edited from, and the version to activate.</summary>
    internal sealed record RollbackRequest(int BaseVersion, int ToVersion);
}
