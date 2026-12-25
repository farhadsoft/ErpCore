using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Catalog.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Catalog.Endpoints;

/// <summary>The values of a product's characteristic (plan 58 part B). A value is deactivated, never deleted: there is no DELETE.</summary>
internal static class ProductCharacteristicEndpoints
{
    /// <summary>The body is a text and a flag; it is read before they can be checked.</summary>
    private const long BodyLimit = 4_096;

    public static RouteGroupBuilder MapProductCharacteristics(this RouteGroupBuilder group)
    {
        group.MapGet("/products/{id:guid}/characteristics", async (
                Guid id,
                IProductCharacteristicService values,
                CancellationToken cancellationToken) =>
            {
                var result = await values.ListAsync(id, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.Read)
            .WithSummary("Lists a product's values")
            .WithDescription("Answers [{ id, value, isActive, version }] by value, deactivated ones included.");

        group.MapPost("/products/{id:guid}/characteristics", async (
                Guid id,
                ProductCharacteristicInput input,
                IProductCharacteristicService values,
                CancellationToken cancellationToken) =>
            {
                var result = await values.CreateAsync(id, input, cancellationToken);
                return result.IsSuccess
                    ? Results.Created($"/api/catalog/products/{id}/characteristics/{result.Value.Id}", result.Value)
                    : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.Write)
            .WithMetadata(new RequestSizeLimitAttribute(BodyLimit))
            .WithSummary("Adds a value to a product")
            .WithDescription("The body is { value }, 1 to 100 characters, taken once per product whatever its case. A product that does not track a characteristic is 422 catalog.characteristics_not_tracked.");

        group.MapPut("/products/{id:guid}/characteristics/{valueId:guid}", async (
                Guid id,
                Guid valueId,
                ProductCharacteristicChange input,
                IProductCharacteristicService values,
                CancellationToken cancellationToken) =>
            {
                var result = await values.UpdateAsync(id, valueId, input, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.Write)
            .WithMetadata(new RequestSizeLimitAttribute(BodyLimit))
            .WithSummary("Renames or deactivates a value")
            .WithDescription("The body is { value, isActive, version }; a stale version is 409 catalog.characteristic_stale. A value is deactivated with isActive:false, never deleted.");

        return group;
    }
}
