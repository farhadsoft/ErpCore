using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Reporting.Application;
using ErpCore.Modules.Sales.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Reporting.Endpoints;

/// <summary>
/// <c>GET /api/search?q=</c>: at most five customers, suppliers, products and sales documents whose name, tax id, code or number
/// contains the text. Any signed-in member may ask; each kind needs its own module's read permission, and a kind the caller may not
/// read is absent from the answer, as a dashboard tile is. A member limited to locations finds the sales documents of those only.
/// </summary>
internal static class SearchEndpoints
{
    public static RouteGroupBuilder MapSearch(this RouteGroupBuilder group)
    {
        group.MapGet("", async (
                string? q,
                HttpContext context,
                IAuthorizationService authorization,
                IDataScope dataScope,
                GlobalSearch search,
                CancellationToken cancellationToken) =>
            {
                // Sales documents belong to a shop: a member limited to locations finds only their shops' ones (GH #620).
                var locations = await dataScope.GetAsync(cancellationToken);
                var scope = new SearchScope(
                    await authorization.HasPermissionAsync(context.User, PartiesPermissions.Read),
                    await authorization.HasPermissionAsync(context.User, CatalogPermissions.Read),
                    await authorization.HasPermissionAsync(context.User, SalesPermissions.Read),
                    locations.IsRestricted ? locations.WarehouseIds : null);
                var result = await search.SearchAsync(q, scope, cancellationToken);
                return result.IsSuccess ? Results.Json(Wire(result.Value)) : ReportingProblems.Failure(result.Error!);
            })
            .RequireAuthorization()
            .WithSummary("Customers, suppliers, products and sales documents matching the text, as far as the caller may read them");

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
                    issueDate = ReportingWire.Date(document.IssueDate),
                    customerId = document.CustomerId,
                    buyerName = document.BuyerName,
                })
                .ToList();
        }

        return body;
    }

    private static object Party(PartySearchHit party) => new { id = party.Id, name = party.Name, taxId = party.TaxId, isActive = party.IsActive };
}
