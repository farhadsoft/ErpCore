using System.Security.Claims;
using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Http;
using ErpCore.Modules.Metadata.Application;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Metadata.Endpoints;

/// <summary>
/// The records of an entity: whatever fields its definition holds, generic over every entity. The request and response shape is the
/// entity's generated schema, so these routes carry no static model: they say so in their OpenAPI summary instead, and a caller reads
/// <c>GET /api/metadata/entities/{name}/schema</c> for the body.
///
/// The permission is entity-dependent: an entity kept in <c>metadata.records</c> needs the metadata record permission, one a module
/// stores needs that module's read or write permission, decided per request from the definition's <c>source</c>.
/// </summary>
internal static class RecordEndpoints
{
    /// <summary>
    /// A body without its <c>data</c> object (the fields sent bare, or <c>"data": null</c>) is the caller's mistake, a 400,
    /// never a null passed on to the service.
    /// </summary>
    private static readonly Error DataRequired = new(
        "metadata.record_data_required",
        "The body needs a \"data\" object holding the record's fields.");

    /// <summary>64 kB per record: far above any form a definition can describe, far below what a wrong loop would send.</summary>
    private const long BodyLimit = 65_536;

    public static RouteGroupBuilder MapRecords(this RouteGroupBuilder group)
    {
        group.MapGet("/records/{entity}", async (
                string entity,
                string? where,
                string? sort,
                int? limit,
                string? cursor,
                string? q,
                RecordService records,
                IAuthorizationService authorization,
                ClaimsPrincipal user,
                CancellationToken cancellationToken) =>
            {
                var permission = records.PermissionFor(entity, write: false);
                if (!await authorization.HasPermissionAsync(user, permission))
                {
                    return MetadataProblems.Forbidden(permission);
                }

                var result = await records.ListAsync(entity, where, sort, limit, cursor, cancellationToken, q);
                return result.IsSuccess
                    ? Results.Ok(new
                    {
                        items = result.Value.Items.Select(View),
                        nextCursor = result.Value.NextCursor,
                    })
                    : MetadataProblems.Failure(result.Error!);
            })
            .RequireAuthorization()
            .WithSummary("Lists the records of an entity")
            .WithDescription("`where` is a JSON array of { field, op, value } (eq, ne, in, lt, lte, gt, gte, contains); `id` is the row's own key and takes eq or in; `q` searches every filterable text field of the definition (case-insensitive, at most 200 characters) and is AND-ed with `where`; `sort` is a field or -field; `limit` 1-100; pass `nextCursor` back as `cursor`. The data shape is defined at runtime by GET /api/metadata/entities/{name}/schema. An entity a module stores needs that module's read permission instead of metadata.records.read.");

        group.MapGet("/records/{entity}/{id:guid}", async (
                string entity,
                Guid id,
                RecordService records,
                IAuthorizationService authorization,
                ClaimsPrincipal user,
                CancellationToken cancellationToken) =>
            {
                var permission = records.PermissionFor(entity, write: false);
                if (!await authorization.HasPermissionAsync(user, permission))
                {
                    return MetadataProblems.Forbidden(permission);
                }

                var result = await records.GetAsync(entity, id, cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(View(result.Value))
                    : MetadataProblems.Failure(result.Error!);
            })
            .RequireAuthorization()
            .WithSummary("Returns one record")
            .WithDescription("The data shape is defined at runtime by GET /api/metadata/entities/{name}/schema. An entity a module stores needs that module's read permission instead of metadata.records.read.");

        group.MapPost("/records/{entity}", async (
                string entity,
                RecordBody body,
                RecordService records,
                IAuthorizationService authorization,
                ClaimsPrincipal user,
                CancellationToken cancellationToken) =>
            {
                var permission = records.PermissionFor(entity, write: true);
                var addOnly = false;
                if (!await authorization.HasPermissionAsync(user, permission))
                {
                    // Adding has a narrower right for some entities; a refusal of one names the record, so it needs the read right too.
                    if (records.AddPermissionFor(entity) is not { } add
                        || !await authorization.HasPermissionAsync(user, add)
                        || !await authorization.HasPermissionAsync(user, records.PermissionFor(entity, write: false)))
                    {
                        return MetadataProblems.Forbidden(permission);
                    }

                    addOnly = true;
                }

                if (body.Data is null)
                {
                    return MetadataProblems.Failure(DataRequired);
                }

                var result = await records.CreateAsync(entity, body.Data, cancellationToken, addOnly);
                return result.IsSuccess
                    ? Results.Created($"/api/metadata/records/{entity}/{result.Value.Id}", View(result.Value))
                    : MetadataProblems.Failure(result.Error!);
            })
            .LimitBody(BodyLimit, MetadataProblems.Failure)
            .RequireAuthorization()
            .WithSummary("Creates a record")
            .WithDescription("The data shape is defined at runtime by GET /api/metadata/entities/{name}/schema. An entity a module stores needs that module's write permission instead of metadata.records.write. A customer can also be added with parties.add_customer (and parties.read): then creditLimit and group must be left empty (parties.add_only_field). For a product: an empty code gets the next code of the company's rule; with the rule off it answers 422 numbering.code_series_disabled.");

        group.MapPut("/records/{entity}/{id:guid}", async (
                string entity,
                Guid id,
                RecordUpdateBody body,
                RecordService records,
                IAuthorizationService authorization,
                ClaimsPrincipal user,
                CancellationToken cancellationToken) =>
            {
                var permission = records.PermissionFor(entity, write: true);
                if (!await authorization.HasPermissionAsync(user, permission))
                {
                    return MetadataProblems.Forbidden(permission);
                }

                if (body.Data is null)
                {
                    return MetadataProblems.Failure(DataRequired);
                }

                var result = await records.UpdateAsync(entity, id, body.Version, body.Data, cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(View(result.Value))
                    : MetadataProblems.Failure(result.Error!);
            })
            .LimitBody(BodyLimit, MetadataProblems.Failure)
            .RequireAuthorization()
            .WithSummary("Updates a record")
            .WithDescription("A version that is not the record's current one is refused with 409 metadata.record_stale. The data shape is defined at runtime by GET /api/metadata/entities/{name}/schema. An entity a module stores needs that module's write permission instead of metadata.records.write.");

        return group;
    }

    private static object View(RecordView record) => new
    {
        id = record.Id,
        version = record.Version,
        data = record.Data,
        createdAt = record.CreatedAt,
        updatedAt = record.UpdatedAt,
        markedForDeletion = record.MarkedForDeletion,
    };

    /// <summary>The values of one record; every field the entity's definition has.</summary>
    internal sealed record RecordBody(JsonObject? Data);

    /// <summary>The values of one record and the version they were read at.</summary>
    internal sealed record RecordUpdateBody(int Version, JsonObject? Data);
}
