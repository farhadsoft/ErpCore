using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Http;
using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Catalog.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Catalog.Endpoints;

/// <summary>The price-setting document, its fill reads and the company's back-dating switch (GH #775).</summary>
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

        group.MapPost("/price-setting/documents/{id:guid}/post", async (
                Guid id,
                IPriceSettingService service,
                CancellationToken cancellationToken,
                [FromBody] PriceSettingPostInput? body = null) =>
            {
                var result = await service.PostAsync(id, body?.Version, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.PricesPost)
            .BodyMayBeMissing()
            .WithSummary("Posts a draft: writes its prices from the document date, takes the number and freezes the document")
            .WithDescription("422 names the row that fails; 409 when the document is not a draft, and 409 catalog.write_contended when the body carries a version and the draft changed since it.");

        group.MapPost("/price-setting/documents/{id:guid}/unpost", async (Guid id, IPriceSettingService service, CancellationToken cancellationToken) =>
            {
                var result = await service.UnpostAsync(id, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.PricesPost)
            .WithSummary("Unposts a posted document, once")
            .WithDescription("409 price_changed_later when a later price replaced one of its rows, 409 in_use when a posted document stands on it; nothing is changed then.");

        group.MapGet("/price-setting/fill", async (
                string? mode,
                Guid? groupId,
                Guid[]? priceListId,
                Guid? fromListId,
                DateOnly? on,
                IPriceFillService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.FillAsync(new PriceFillQuery(mode, groupId, priceListId ?? [], fromListId, on), cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.Read)
            .WithSummary("Reads the products a fill adds to a price document, with their prices on a date")
            .WithDescription("`mode` is group (`groupId`, subgroups included), all, without-price (no price in at least one chosen list) or copy (`fromListId`; `fromPrice` is the price to copy). `priceListId` is repeated, 1 to 20 times, and `on` is yyyy-MM-dd. A list without a price is left out, never zero. More than 5000 products is a 422. Nothing is written.");

        group.MapGet("/price-setting/current-prices", async (
                Guid? documentId,
                Guid[]? productId,
                Guid[]? priceListId,
                DateOnly? on,
                IPriceFillService service,
                CancellationToken cancellationToken) =>
            {
                var result = await service.CurrentPricesAsync(new CurrentPricesQuery(documentId, productId ?? [], priceListId ?? [], on), cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.Read)
            .WithSummary("Reads the prices in force on a date for the products of a price document")
            .WithDescription("Name a stored document (`documentId`) or repeat `productId`, 1 to 100 times; `priceListId` is repeated, 1 to 20 times. The answer comes from the price lists, never from the draft's new prices; an unknown product is left out.");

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
