using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Catalog.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Catalog.Endpoints;

/// <summary>The products at "not subject to VAT" and the change of their rate, for the VAT status card (GH #89).</summary>
internal static class ProductVatRateEndpoints
{
    public static RouteGroupBuilder MapProductVatRates(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        group.MapGet("/products/not-subject", async (
                string? search,
                string? after,
                int? limit,
                IProductVatRateService products,
                CancellationToken cancellationToken) =>
            {
                var result = await products.ListNotSubjectAsync(search, after, limit, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.Read)
            .WithSummary("Lists the products whose VAT rate is \"not subject\"")
            .WithDescription("By code, without products marked for deletion. `total` counts all that match `search` (name or code); `limit` is 50 by default and at most 200; `next` is the `after` of the following page, or null.");

        // Two rights: it changes products, and it changes how they are taxed.
        group.MapPost("/products/vat-rate", async (
                VatRateChangeInput input,
                IProductVatRateService products,
                CancellationToken cancellationToken) =>
            {
                var result = await products.ChangeAsync(input, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogProblems.Failure(result.Error!);
            })
            .RequirePermission(CatalogPermissions.Write)
            .RequirePermission(CatalogPermissions.VatManage)
            .WithSummary("Moves products from \"not subject\" to another VAT rate")
            .WithDescription("Send either `products` ({ id, version }, at most 500) or `all`: true, which covers every product at \"not subject\" that matches `search`, without the ids in `except`. A product changed by somebody else since it was read stays as it is and is listed in `notChanged`; one already at the rate is left alone. Posted documents and drafts do not change.");

        return group;
    }
}
