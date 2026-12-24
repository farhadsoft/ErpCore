using ErpCore.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;

namespace ErpCore.Infrastructure.Authorization;

/// <summary>
/// Refuses a member who is limited to some locations on every <c>/api</c> and <c>/mcp</c> route that does not say it can answer
/// them (GH #620). It runs after authorization, so a missing permission is refused first. A route with no declaration, or with
/// more than one, refuses them too.
/// </summary>
public sealed class DataScopeMiddleware(RequestDelegate next)
{
    public const string OutOfScopeCode = "access.out_of_scope";

    public async Task InvokeAsync(HttpContext context, IDataScope scope)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(scope);

        if (IsGuarded(context) && !Answers(context.GetEndpoint()!)
            && (await scope.GetAsync(context.RequestAborted)).IsRestricted)
        {
            await TenantResolutionMiddleware.ProblemAsync(
                context,
                StatusCodes.Status403Forbidden,
                "Outside your locations",
                OutOfScopeCode);
            return;
        }

        await next(context);
    }

    // An endpoint that answers without a session (the build id, the /api fallback) has no member whose scope could apply.
    private static bool IsGuarded(HttpContext context) =>
        (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
            || context.Request.Path.StartsWithSegments("/mcp", StringComparison.OrdinalIgnoreCase))
        && context.GetEndpoint() is { } endpoint
        && endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null
        && (endpoint.Metadata.GetMetadata<IAuthorizeData>() is not null || endpoint.Metadata.GetMetadata<AuthorizationPolicy>() is not null);

    private static bool Answers(Endpoint endpoint) =>
        endpoint.Metadata.GetOrderedMetadata<DataScopeRule>() is [{ Class: not DataScopeClass.Refused }];
}
