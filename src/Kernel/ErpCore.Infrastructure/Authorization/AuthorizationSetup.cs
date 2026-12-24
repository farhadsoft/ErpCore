using System.Security.Claims;
using ErpCore.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ErpCore.Infrastructure.Authorization;

public static class AuthorizationSetup
{
    /// <summary>
    /// Authorization with permissions: the default policies, the provider that understands <c>permission:&lt;permission&gt;</c>, and the
    /// handler that asks the current company.
    /// </summary>
    public static IServiceCollection AddErpAuthorization(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddAuthorization();

        // AddAuthorization registers the default provider with TryAdd; replacing it is the only way to take its place.
        services.Replace(ServiceDescriptor.Singleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>());
        // Appended, not TryAdd: another feature may already have registered a handler, and ours must run too.
        services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();

        services.AddHttpContextAccessor();
        services.TryAddScoped<IDataScope, RequestDataScope>();
        return services;
    }

    /// <summary><c>.RequirePermission(MetadataPermissions.DefinitionsRead)</c>: authenticated, and the current company grants it.</summary>
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.RequireAuthorization(PermissionPolicyProvider.PolicyName(permission));
    }

    /// <summary>
    /// Checks one permission whose name is only known at request time: a record route over an entity a module stores authorizes that
    /// module's permission instead of the metadata one. The policy provider still refuses an undeclared permission.
    /// </summary>
    public static async Task<bool> HasPermissionAsync(
        this IAuthorizationService authorization,
        ClaimsPrincipal user,
        string permission)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(user);

        return (await authorization.AuthorizeAsync(user, PermissionPolicyProvider.PolicyName(permission))).Succeeded;
    }

    /// <summary>
    /// The same question asked outside an endpoint, where there is no policy pipeline: a message handler, a tool. It reads the caller
    /// and the company the tenant middleware published, and asks the resolver the permission handler asks.
    /// </summary>
    public static async Task<bool> HasPermissionAsync(
        ITenantAccessResolver access,
        TenantContext tenant,
        string permission,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentException.ThrowIfNullOrWhiteSpace(permission);

        return tenant is { Current: { } tenantId, UserId: { } userId }
            && (await access.GetAsync(userId, tenantId, cancellationToken)).Has(permission);
    }
}
