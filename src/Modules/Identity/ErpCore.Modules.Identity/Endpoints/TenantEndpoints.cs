using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Application;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Identity.Endpoints;

/// <summary>The companies the signed-in user may work in: the SPA's tenant switcher lists them.</summary>
internal static class TenantEndpoints
{
    public static RouteGroupBuilder MapTenants(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        group.MapGet("/me/tenants", ListAsync).RequireAuthorization().ScopeNotLocationData("the companies of the user");
        return group;
    }

    private static async Task<IResult> ListAsync(
        HttpContext context,
        [FromServices] IMembershipDirectory memberships)
    {
        if (!Guid.TryParse(context.User.FindFirst(ErpClaims.Subject)?.Value, out var userId))
        {
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "The token does not name a user");
        }

        var tenants = await memberships.ListTenantsAsync(userId, context.RequestAborted);
        return Results.Ok(tenants.Select(tenant => new { tenantId = tenant.Id.Value, name = tenant.Name }));
    }
}
