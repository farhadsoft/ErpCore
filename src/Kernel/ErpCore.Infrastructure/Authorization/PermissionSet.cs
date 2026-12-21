using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Infrastructure.Authorization;

/// <summary>
/// Every permission the modules declare, collected at registration time. The policy provider refuses a policy for an unknown
/// permission, so a typo in a permission string fails the first request instead of silently allowing nothing (or everything).
/// </summary>
public sealed class PermissionSet
{
    private readonly HashSet<string> _known = new(StringComparer.Ordinal);

    public IReadOnlyCollection<string> All => _known;

    public bool Contains(string permission) => _known.Contains(permission);

    public void Add(IEnumerable<string> permissions)
    {
        ArgumentNullException.ThrowIfNull(permissions);

        foreach (var permission in permissions)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(permission);
            if (!_known.Add(permission))
            {
                throw new InvalidOperationException($"The permission '{permission}' is declared twice.");
            }
        }
    }
}

public static class PermissionRegistration
{
    /// <summary>Declares the permissions of one module. Called from <c>&lt;Module&gt;.Register</c>.</summary>
    public static IServiceCollection AddPermissions(this IServiceCollection services, params string[] permissions) =>
        services.AddPermissions((IEnumerable<string>) permissions);

    public static IServiceCollection AddPermissions(this IServiceCollection services, IEnumerable<string> permissions)
    {
        ArgumentNullException.ThrowIfNull(services);

        // Registrations run in one pass before the container is built, so the set accumulates on its registered instance.
        var existing = services.LastOrDefault(descriptor =>
            descriptor.ServiceType == typeof(PermissionSet) && descriptor.ImplementationInstance is PermissionSet);
        var set = existing?.ImplementationInstance as PermissionSet ?? new PermissionSet();
        if (existing is null)
        {
            services.AddSingleton(set);
        }

        set.Add(permissions);
        return services;
    }
}
