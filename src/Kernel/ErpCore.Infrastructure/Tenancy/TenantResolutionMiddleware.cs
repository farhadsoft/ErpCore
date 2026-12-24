using ErpCore.Infrastructure.Authorization;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Infrastructure.Tenancy;

/// <summary>
/// Turns the token into the tenant context: <c>sub</c> becomes the current user and <c>tenant_id</c> the current company, after
/// checking that the membership is still active. A request that carries a company the user no longer belongs to stops here with a
/// 403 problem instead of running against empty row sets.
/// </summary>
public sealed class TenantResolutionMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, TenantContext tenantContext, ITenantAccessResolver access)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(access);

        var principal = context.User;
        if (principal.Identity?.IsAuthenticated != true)
        {
            await next(context);
            return;
        }

        if (!Guid.TryParse(principal.FindFirst(ErpClaims.Subject)?.Value, out var userId))
        {
            await ProblemAsync(context, StatusCodes.Status403Forbidden, "The token does not name a user", "identity.invalid_token");
            return;
        }

        // The user is published first: the membership table admits a user's own rows through app.user_id.
        tenantContext.UserId = userId;

        if (!Guid.TryParse(principal.FindFirst(ErpClaims.TenantId)?.Value, out var tenantValue))
        {
            // A machine client has no company. Row-level security then returns no rows, which is the correct answer for it.
            await next(context);
            return;
        }

        var tenantId = new TenantId(tenantValue);

        // Set before the resolver runs: the role tables are row-level secured too.
        tenantContext.Current = tenantId;

        if (CanRecover(context.Request.Path))
        {
            // The endpoints that let a user choose another company, sign in again or sign out must work even when the company this
            // session names has just been revoked; each of them does its own check.
            await next(context);
            return;
        }

        var result = await access.GetAsync(userId, tenantId, context.RequestAborted);
        if (!result.IsActive)
        {
            tenantContext.Current = null;
            await ProblemAsync(context, StatusCodes.Status403Forbidden, "Company access denied", "tenancy.membership_inactive");
            return;
        }

        await next(context);
    }

    /// <summary>Login, logout, the company switch and the account pages stay reachable for a session whose company was revoked.</summary>
    private static bool CanRecover(PathString path) =>
        RecoveryPaths.Any(prefix => path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase));

    private static readonly string[] RecoveryPaths = ["/bff/login", "/bff/logout", "/bff/tenant", "/connect", "/Account"];

    internal static async Task ProblemAsync(HttpContext context, int status, string title, string code)
    {
        context.Response.StatusCode = status;
        await context.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails
            {
                Status = status,
                Title = title,
                Extensions = { ["code"] = code },
            },
        });
    }
}
