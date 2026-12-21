using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace ErpCore.Infrastructure.Authorization;

/// <summary>
/// The one policy provider: a <c>permission:&lt;permission&gt;</c> policy is built on demand from the declared permissions, anything
/// else goes to the default provider. An undeclared permission throws, so a typo cannot quietly protect nothing.
/// </summary>
internal sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options, PermissionSet permissions)
    : DefaultAuthorizationPolicyProvider(options)
{
    public const string Prefix = "permission:";

    public static string PolicyName(string permission) => Prefix + permission;

    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (!policyName.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return await base.GetPolicyAsync(policyName);
        }

        var permission = policyName[Prefix.Length..];
        if (!permissions.Contains(permission))
        {
            throw new InvalidOperationException($"Unknown permission '{permission}': declare it in its module with AddPermissions.");
        }

        return new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .AddRequirements(new PermissionRequirement(permission))
            .Build();
    }
}
