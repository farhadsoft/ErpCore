using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Catalog.Domain;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Catalog.Endpoints;

/// <summary>
/// The catalog routes the generic record form cannot express: the VAT rates and units of the current company, a product's barcodes, and
/// the price lists. Creating and editing the product itself goes through <c>/api/metadata/records/product</c>, which delegates to this
/// module's record provider.
/// </summary>
internal static class CatalogEndpoints
{
    public static RouteGroupBuilder MapCatalog(this RouteGroupBuilder group)
    {
        group.MapGet("/vat-rates", async (
                IVatPolicyQuery vat,
                ITenantProfileQuery profiles,
                IClock clock,
                CancellationToken cancellationToken) =>
            {
                var policy = await vat.GetAsync(await profiles.TodayAsync(clock, cancellationToken), cancellationToken);
                return Results.Ok(policy?.Rates.Select(VatRateView) ?? []);
            })
            .RequirePermission(CatalogPermissions.Read)
            .WithSummary("The VAT rates of the current company's country that are valid today, with whether the company offers each one and which is its default");

        group.MapPut("/vat-rates/{code}", async (
                string code,
                VatRateSettingInput input,
                IVatRateSettingsService settings,
                CancellationToken cancellationToken) =>
            {
                var result = await settings.SetAsync(code, input, cancellationToken);
                return result.IsSuccess ? Results.Ok(VatRateView(result.Value)) : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.VatManage)
            .WithSummary("Sets whether the company offers a legal VAT rate of its country and whether it is the default")
            .WithDescription("The body is { isEnabled, isDefault }; both are required. A rate the country does not have today is 404 catalog.vat_rate_unknown; a default that is not offered is 422 catalog.vat_default_must_be_enabled; switching off the default is 409 catalog.vat_default_in_use (set another default first); switching off the last offered rate is 409 catalog.vat_last_rate; another default for a company that is not a VAT payer is 409 catalog.vat_not_payer. A new default clears the old one. Products, drafts and posted documents keep their rate.");

        group.MapGet("/units", () => Results.Ok(UnitsOfMeasure.Codes.Select(code => new { code })))
            .RequirePermission(CatalogPermissions.Read)
            .WithSummary("The units of measure a product may be sold in");

        group.MapPost("/products/{id:guid}/mark-for-deletion", (Guid id, ICatalogService catalog, CancellationToken cancellationToken) =>
                MarkAsync(catalog, id, marked: true, cancellationToken))
            .RequirePermission(CatalogPermissions.Write)
            .WithSummary("Marks a product for deletion")
            .WithDescription("The product stays in the catalog and on existing documents, but is not accepted on a new one until it is unmarked. `isActive` is not changed. Repeating the call changes nothing.");

        group.MapPost("/products/{id:guid}/unmark-for-deletion", (Guid id, ICatalogService catalog, CancellationToken cancellationToken) =>
                MarkAsync(catalog, id, marked: false, cancellationToken))
            .RequirePermission(CatalogPermissions.Write)
            .WithSummary("Removes the deletion mark from a product")
            .WithDescription("Repeating the call changes nothing.");

        group.MapPost("/products/{id:guid}/barcodes", async (
                Guid id,
                BarcodeInput input,
                ICatalogService catalog,
                CancellationToken cancellationToken) =>
            {
                var result = await catalog.AddBarcodeAsync(id, input, cancellationToken);
                return result.IsSuccess
                    ? Results.Created($"/api/catalog/products/{id}/barcodes/{result.Value.Id}", result.Value)
                    : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.Write)
            .WithSummary("Adds a barcode to a product")
            .WithDescription("An EAN-13 or EAN-8 must carry a correct check digit (catalog.barcode_invalid); a code another product uses is catalog.barcode_taken.");

        group.MapDelete("/products/{id:guid}/barcodes/{barcodeId:guid}", async (
                Guid id,
                Guid barcodeId,
                ICatalogService catalog,
                CancellationToken cancellationToken) =>
            {
                var result = await catalog.DeleteBarcodeAsync(id, barcodeId, cancellationToken);
                return result.IsSuccess ? Results.NoContent() : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.Write)
            .WithSummary("Removes a barcode from a product");

        group.MapGet("/barcodes", async (string? code, ICatalogService catalog, CancellationToken cancellationToken) =>
            {
                var result = await catalog.FindBarcodeAsync(code, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.Read)
            .WithSummary("Finds a product by its whole barcode")
            .WithDescription("`code` matches exactly, letter case included; spaces at its ends are ignored. The answer is a list of one barcode or none, never a 404. An inactive or marked product is found too.");

        group.MapGet("/price-lists", async (ICatalogService catalog, CancellationToken cancellationToken) =>
            {
                var result = await catalog.ListPriceListsAsync(cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.Read)
            .WithSummary("Lists the price lists of the company");

        group.MapPost("/price-lists", async (
                PriceListInput input,
                ICatalogService catalog,
                CancellationToken cancellationToken) =>
            {
                var result = await catalog.CreatePriceListAsync(input, cancellationToken);
                return result.IsSuccess
                    ? Results.Created($"/api/catalog/price-lists/{result.Value.Id}", result.Value)
                    : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.PricesPost)
            .WithSummary("Creates a price list in the company's base currency")
            .WithDescription("A list made the default clears the previous default; there is at most one per company. A name another list has, without regard to case, is `409` `catalog.price_list_name_taken`; `Kod` and `Ad`, the price file's own columns, are `400` `catalog.price_list_name_reserved`.");

        group.MapPut("/price-lists/{id:guid}/items", async (
                Guid id,
                PriceItemInput input,
                ICatalogService catalog,
                CancellationToken cancellationToken) =>
            {
                var result = await catalog.UpsertPriceItemAsync(id, input, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.PricesPost)
            .WithSummary("Sets the net price of a product in a list from a date")
            .WithDescription("The body is { productId, unitPrice, validFrom }; unitPrice is a decimal string, never a JSON number. 409 catalog.price_setting.already_set when a posted price document has set the price of that list, product and date; `faults` names the document.");

        group.MapGet("/price-lists/{id:guid}/price", async (
                Guid id,
                Guid productId,
                DateOnly? on,
                ICatalogService catalog,
                ITenantProfileQuery profiles,
                IClock clock,
                CancellationToken cancellationToken) =>
            {
                var result = await catalog.PriceAsync(
                    id,
                    productId,
                    on ?? await profiles.TodayAsync(clock, cancellationToken),
                    cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.Read)
            .WithSummary("The price of a product in a list on a date")
            .WithDescription("Returns the item with the latest validFrom not after `on` (today when omitted).");

        return group;
    }

    private static async Task<IResult> MarkAsync(ICatalogService catalog, Guid id, bool marked, CancellationToken cancellationToken)
    {
        var result = await catalog.SetDeletionMarkAsync(id, marked, cancellationToken);
        return result.IsSuccess ? Results.NoContent() : CatalogProblems.Failure(result.Error!);
    }

    /// <summary>One VAT rate on the wire, the same shape for the list and for the answer to a change.</summary>
    private static object VatRateView(VatRateDto rate) =>
        new
        {
            code = rate.Code,
            percent = rate.Percent,
            category = rate.Category.ToString(),
            label = rate.Label,
            validFrom = rate.ValidFrom,
            validTo = rate.ValidTo,
            isEnabled = rate.IsEnabled,
            isDefault = rate.IsDefault,
        };
}
