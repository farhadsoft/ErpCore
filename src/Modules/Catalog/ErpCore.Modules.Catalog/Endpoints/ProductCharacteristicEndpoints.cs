using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Authorization;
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

        group.MapGet("/products/{id:guid}/characteristic-tracking", async (
                Guid id,
                IProductCharacteristicService values,
                CancellationToken cancellationToken) =>
            {
                var result = await values.GetTrackingAsync(id, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.Read)
            .WithSummary("Whether a product is kept by its characteristic")
            .WithDescription("Answers { isTracked, isSwitchedOn }: the product's mark and the company switch. Lines of the product name a value only when both are true.");

        group.MapPut("/products/{id:guid}/characteristic-tracking", async (
                Guid id,
                CharacteristicTrackingInput input,
                IProductCharacteristicService values,
                IAuthorizationService authorization,
                HttpContext context,
                CancellationToken cancellationToken) =>
            {
                var result = await values.SetTrackingAsync(id, input, cancellationToken);
                if (result.IsSuccess)
                {
                    return Results.Ok(result.Value);
                }

                // The numbers of the orders are a reading of sales, which a warehouse member does not have.
                var error = result.Error!;
                if (error.Code == "catalog.tracking_on_orders"
                    && !await authorization.HasPermissionAsync(context.User, SalesPermissions.Read))
                {
                    var count = error.Extensions!["orderCount"];
                    error = new Error(
                        error.Code,
                        $"Unfinished orders that name a value of this product: {count}. They have to be finished or changed first.",
                        Extensions: new Dictionary<string, object?> { ["orderCount"] = count });
                }

                return CatalogProblems.Failure(error);
            })
            .RequirePermission(CatalogPermissions.Write)
            .WithMetadata(new RequestSizeLimitAttribute(BodyLimit))
            .WithSummary("Marks a product as kept by its characteristic, or removes the mark")
            .WithDescription("The body is { isTracked }. Marking needs the company switch on (409 inventory.characteristics_off) and goods (422 catalog.kind_tracks_characteristic). Removing is refused while there is stock under a value (409 catalog.tracking_in_stock, with `values`) or an unfinished order still has something to sell on a line naming one (409 catalog.tracking_on_orders; with `orderCount`; `orders` comes only to a caller with sales.read). Repeating the call changes nothing.");

        return group;
    }
}
