using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Reporting.Application;
using ErpCore.Modules.Sales.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Reporting.Endpoints;

/// <summary>
/// <c>GET /api/search?q=</c>: at most five hits of each kind of record and document whose number, name, tax id or code contains the
/// text. Any signed-in member may ask; each kind needs its own list's permission, and a member limited to locations finds what their
/// lists show them.
/// </summary>
internal static class SearchEndpoints
{
    public static RouteGroupBuilder MapSearch(this RouteGroupBuilder group)
    {
        group.MapGet("", async (
                string? q,
                HttpContext context,
                IAuthorizationService authorization,
                GlobalSearch search,
                CancellationToken cancellationToken) =>
            {
                var scope = new SearchScope(
                    await authorization.HasPermissionAsync(context.User, PartiesPermissions.Read),
                    await authorization.HasPermissionAsync(context.User, CatalogPermissions.Read),
                    await authorization.HasPermissionAsync(context.User, SalesPermissions.Read),
                    await authorization.HasPermissionAsync(context.User, InventoryPermissions.Read),
                    await authorization.HasPermissionAsync(context.User, PaymentsPermissions.Out),
                    await authorization.HasPermissionAsync(context.User, PaymentsPermissions.ShopExpense));
                var result = await search.SearchAsync(q, scope, cancellationToken);
                return result.IsSuccess ? Results.Json(Wire(result.Value)) : ReportingProblems.Failure(result.Error!);
            })
            .RequireAuthorization()
            .WithSummary("Customers, suppliers, products and documents matching the text, as far as the caller may read them");

        return group;
    }

    private static Dictionary<string, object> Wire(SearchView view)
    {
        var body = new Dictionary<string, object> { ["query"] = view.Query };
        if (view.Customers is { } customers)
        {
            body["customers"] = customers.Select(Party).ToList();
        }

        if (view.Suppliers is { } suppliers)
        {
            body["suppliers"] = suppliers.Select(Party).ToList();
        }

        if (view.Products is { } products)
        {
            body["products"] = products.Select(product => new
                {
                    id = product.Id,
                    code = product.Code,
                    name = product.Name,
                    isActive = product.IsActive,
                    markedForDeletion = product.DeletionMarked,
                })
                .ToList();
        }

        if (view.Documents is { } documents)
        {
            body["documents"] = documents.Select(document => new
                {
                    id = document.Id,
                    kind = document.Kind,
                    number = document.Number,
                    date = ReportingWire.Date(document.Date),
                    name = document.Name,
                    reference = document.Reference,
                })
                .ToList();
        }

        body["more"] = view.More;
        return body;
    }

    private static object Party(PartySearchHit party) => new { id = party.Id, name = party.Name, taxId = party.TaxId, isActive = party.IsActive };
}
