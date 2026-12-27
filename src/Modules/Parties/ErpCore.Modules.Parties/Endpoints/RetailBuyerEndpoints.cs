using System.Text.Json.Serialization;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Parties.Application;
using ErpCore.Modules.Parties.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Parties.Endpoints;

/// <summary>The retail buyer of each shop. Setting one up is company set-up, so it takes the company's right, not the party's.</summary>
internal static class RetailBuyerEndpoints
{
    public static RouteGroupBuilder MapRetailBuyers(this RouteGroupBuilder group)
    {
        group.MapGet("/retail-buyers", async (IRetailBuyerService buyers, CancellationToken cancellationToken) =>
                Results.Ok(await buyers.ListAsync(cancellationToken)))
            .RequirePermission(PartiesPermissions.Read)
            .WithSummary("Lists the retail buyers of the company's shops");

        group.MapPut("/retail-buyers/{warehouseId:guid}", async (
                Guid warehouseId,
                RetailBuyerRequest request,
                IRetailBuyerService buyers,
                CancellationToken cancellationToken) =>
            {
                var result = await buyers.SetAsync(warehouseId, request.Offered, cancellationToken);
                if (result.IsFailure)
                {
                    return PartiesProblems.Failure(result.Error!);
                }

                return result.Value is { } buyer ? Results.Ok(buyer) : Results.NoContent();
            })
            .RequirePermission(IdentityPermissions.CompanyManage)
            .WithSummary("Creates, brings back or stops offering a shop's retail buyer")
            .WithDescription(
                "204 when offered is false and the warehouse has no retail buyer. An unknown or inactive warehouse is "
                + "400 parties.retail_buyer_warehouse_invalid.");

        return group;
    }

    /// <summary>The body: <c>{"offered":true}</c>. The field is required, so an empty body cannot switch a buyer off.</summary>
    internal sealed record RetailBuyerRequest([property: JsonRequired] bool Offered);
}
