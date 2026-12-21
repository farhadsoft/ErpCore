using ErpCore.Infrastructure.Authorization;
using ErpCore.SharedKernel;
using Microsoft.Extensions.Caching.Hybrid;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// The keys of the access cache, and how to drop them. A membership or a role change invalidates the entry of every affected user,
/// so the next request sees it: permissions never live in a token.
/// </summary>
internal static class AccessCache
{
    /// <summary>How long a permission answer is trusted; short, because a revoked role must take effect quickly.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    public static string Key(Guid userId, TenantId tenantId) => $"access:{userId}:{tenantId.Value}";

    public static ValueTask InvalidateAsync(HybridCache cache, Guid userId, TenantId tenantId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cache);
        return cache.RemoveAsync(Key(userId, tenantId), cancellationToken);
    }
}
