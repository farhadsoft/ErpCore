using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Catalog.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Catalog.Endpoints;

/// <summary>The price-setting document (draft side) and the company's back-dating switch (GH #775, PR B1).</summary>
internal static class PriceSettingEndpoints
{
    public static RouteGroupBuilder MapPriceSetting(this RouteGroupBuilder group)
    {
        group.MapGet("/price-setting/documents", async (
                DateOnly? from,
                DateOnly? to,
                IPriceSettingService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.ListAsync(from, to, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.Read)
            .WithSummary("Lists the price documents, newest first")
            .WithDescription("Optional from and to filter by document date. A caller without the cost permission does not count the cost list.");

        group.MapGet("/price-setting/documents/{id:guid}", async (Guid id, IPriceSettingService service, CancellationToken cancellationToken) =>
            {
                var result = await service.GetAsync(id, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.Read)
            .WithSummary("Reads one price document with its lists, products and new prices");

        group.MapPost("/price-setting/documents", async (PriceSettingInput input, IPriceSettingService service, CancellationToken cancellationToken) =>
            {
                var result = await service.CreateAsync(input, cancellationToken);
                return result.IsSuccess
                    ? Results.Created($"/api/catalog/price-setting/documents/{result.Value.Id}", result.Value)
                    : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.Write)
            .WithSummary("Creates a draft price document")
            .WithDescription("At most 20 price lists, 5000 products and 20000 prices. Prices are decimal strings with at most four decimals.");

        group.MapPut("/price-setting/documents/{id:guid}", async (
                Guid id,
                PriceSettingInput input,
                IPriceSettingService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.UpdateAsync(id, input, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.Write)
            .WithSummary("Replaces a draft's lists, products and prices")
            .WithDescription("The body carries the version that was read; a draft changed in between answers 409 catalog.write_contended.");

        group.MapDelete("/price-setting/documents/{id:guid}", async (Guid id, IPriceSettingService service, CancellationToken cancellationToken) =>
            {
                var result = await service.DeleteAsync(id, cancellationToken);
                return result.IsSuccess ? Results.NoContent() : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.Write)
            .WithSummary("Deletes a draft; a posted or unposted document is never deleted");

        group.MapGet("/price-settings", async (IPriceSettingService service, CancellationToken cancellationToken) =>
            {
                var result = await service.GetSettingsAsync(cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.Read)
            .WithSummary("Reads the company's price settings");

        group.MapPut("/price-settings", async (PriceSettingsInput input, IPriceSettingService service, CancellationToken cancellationToken) =>
            {
                var result = await service.SetSettingsAsync(input, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.SettingsManage)
            .WithSummary("Allows or refuses prices that start before today")
            .WithDescription("The body is { allowPastDates }. The default is off.");

        return group;
    }
}
