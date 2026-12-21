using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Catalog.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Catalog.Endpoints;

/// <summary>
/// The product tree: <c>/api/catalog/product-groups</c>. The product list filters by a group and its subgroups through the
/// generic record list (<c>filter[group]=…</c>); these routes keep the tree itself.
/// </summary>
internal static class ProductGroupEndpoints
{
    public static RouteGroupBuilder MapProductGroups(this RouteGroupBuilder group)
    {
        group.MapGet("/product-groups", async (IProductGroupService groups, CancellationToken cancellationToken) =>
            {
                var result = await groups.ListAsync(cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.Read)
            .WithSummary("The company's product groups, flat, with each one's parentId and how many products sit directly in it");

        group.MapPost("/product-groups", async (
                ProductGroupInput input,
                IProductGroupService groups,
                CancellationToken cancellationToken) =>
            {
                var result = await groups.CreateAsync(input, cancellationToken);
                return result.IsSuccess
                    ? Results.Created($"/api/catalog/product-groups/{result.Value.Id}", result.Value)
                    : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.Write)
            .WithSummary("Creates a product group, at the top or under a parent")
            .WithDescription("The body is { name, parentId }. A sixth level is 422 catalog.group_too_deep; an unknown parent is 404 catalog.group_not_found.");

        group.MapPut("/product-groups/{id:guid}", async (
                Guid id,
                ProductGroupRename input,
                IProductGroupService groups,
                CancellationToken cancellationToken) =>
            {
                var result = await groups.RenameAsync(id, input, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.Write)
            .WithSummary("Renames a product group")
            .WithDescription("The body is { name, version }; a stale version is 409 catalog.group_stale.");

        group.MapPost("/product-groups/{id:guid}/move", async (
                Guid id,
                ProductGroupMove input,
                IProductGroupService groups,
                CancellationToken cancellationToken) =>
            {
                var result = await groups.MoveAsync(id, input, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.Write)
            .WithSummary("Moves a product group under another group, or to the top with a null parentId")
            .WithDescription("The body is { parentId, version }. Moving a group under itself or one of its subgroups is 422 catalog.group_cycle; a move that would put any group of its subtree on a sixth level is 422 catalog.group_too_deep.");

        group.MapDelete("/product-groups/{id:guid}", async (Guid id, IProductGroupService groups, CancellationToken cancellationToken) =>
            {
                var result = await groups.DeleteAsync(id, cancellationToken);
                return result.IsSuccess ? Results.NoContent() : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.Write)
            .WithSummary("Deletes an empty product group")
            .WithDescription("A group that still holds a subgroup or any product, marked or inactive ones included, is 409 catalog.group_not_empty.");

        group.MapPost("/product-groups/assign", async (
                ProductGroupAssignment input,
                IProductGroupService groups,
                CancellationToken cancellationToken) =>
            {
                var result = await groups.AssignAsync(input, cancellationToken);
                return result.IsSuccess ? Results.Ok(new { moved = result.Value }) : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.Write)
            .WithSummary("Puts products into a group, or at the top with a null groupId")
            .WithDescription("The body is { productIds, groupId }, 1 to 500 ids. An unknown product refuses the whole request (404 catalog.not_found). Returns how many products actually moved.");

        return group;
    }
}
