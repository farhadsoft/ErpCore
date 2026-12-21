using ErpCore.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;

namespace ErpCore.Infrastructure.Authorization;

/// <summary>One permission the caller must hold in the current company.</summary>
public sealed record PermissionRequirement(string Permission) : IAuthorizationRequirement;

/// <summary>
/// Turns a <c>permission:&lt;permission&gt;</c> policy into "authenticated, and the current company grants it". Permissions are read
/// from the database on every check (through the resolver's short cache), never from a claim, so a revoked role takes effect
/// within a minute instead of when the token expires.
/// </summary>
internal sealed class PermissionAuthorizationHandler(TenantContext tenantContext, ITenantAccessResolver access)
    : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);

        var cancellationToken = (context.Resource as HttpContext)?.RequestAborted ?? CancellationToken.None;
        if (await AuthorizationSetup.HasPermissionAsync(access, tenantContext, requirement.Permission, cancellationToken))
        {
            context.Succeed(requirement);
        }
    }
}
