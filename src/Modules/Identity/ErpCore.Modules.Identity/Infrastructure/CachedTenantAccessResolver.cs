using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// Reads a user's permissions in one company, cached for a minute. The entry carries the time it was loaded so the clock, not only
/// the cache, decides when it is stale: a test (or a revocation) does not have to wait for a timer.
/// </summary>
internal sealed class CachedTenantAccessResolver(IdentityDbContext db, HybridCache cache, TenantContext tenantContext, IClock clock)
    : ITenantAccessResolver
{
    public async ValueTask<TenantAccess> GetAsync(Guid userId, TenantId tenantId, CancellationToken cancellationToken)
    {
        var key = AccessCache.Key(userId, tenantId);
        var snapshot = await cache.GetOrCreateAsync(
            key,
            (db, userId, tenantId, clock, tenantContext),
            LoadAsync,
            EntryOptions,
            cancellationToken: cancellationToken);

        if (clock.UtcNow - snapshot.LoadedAt < AccessCache.Lifetime)
        {
            return snapshot.ToAccess();
        }

        // Expired by the clock: drop it and read again, so a change is never honoured late.
        await cache.RemoveAsync(key, cancellationToken);
        snapshot = await LoadAsync((db, userId, tenantId, clock, tenantContext), cancellationToken);
        await cache.SetAsync(key, snapshot, EntryOptions, cancellationToken: cancellationToken);

        return snapshot.ToAccess();
    }

    private static HybridCacheEntryOptions EntryOptions => new()
    {
        Expiration = AccessCache.Lifetime,
        LocalCacheExpiration = AccessCache.Lifetime,
    };

    private static async ValueTask<AccessSnapshot> LoadAsync(
        (IdentityDbContext Db, Guid UserId, TenantId TenantId, IClock Clock, TenantContext Tenant) state,
        CancellationToken cancellationToken)
    {
        // The role tables are row-level secured: the asked user and company must be published before they are read. The request keeps
        // its own identity afterwards, also when the read fails: the question may be about another member, and what the request
        // records next must name the one who sent it.
        var (user, company) = (state.Tenant.UserId, state.Tenant.Current);
        state.Tenant.UserId = state.UserId;
        state.Tenant.Current = state.TenantId;
        try
        {
            return await ReadAsync(state, cancellationToken);
        }
        finally
        {
            state.Tenant.UserId = user;
            state.Tenant.Current = company;
        }
    }

    private static async Task<AccessSnapshot> ReadAsync(
        (IdentityDbContext Db, Guid UserId, TenantId TenantId, IClock Clock, TenantContext Tenant) state,
        CancellationToken cancellationToken)
    {
        var membership = await state.Db.Memberships
            .Where(m => m.UserId == state.UserId && m.TenantId == state.TenantId && m.Status == MembershipStatus.Active)
            .Select(m => m.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (membership == default)
        {
            return new AccessSnapshot(false, [], false, [], state.Clock.UtcNow);
        }

        var permissions = await (
                from link in state.Db.MembershipRoles
                join granted in state.Db.RolePermissions on link.RoleId equals granted.RoleId
                where link.MembershipId == membership && granted.TenantId == state.TenantId
                select granted.Permission)
            .Distinct()
            .ToListAsync(cancellationToken);

        // The location limit (GH #620). A holder of every permission is never limited, whatever a row says.
        var limited = !permissions.Contains(TenantAccess.AllPermissions)
            && await state.Db.MembershipScopes.AnyAsync(
                s => s.MembershipId == membership && s.TenantId == state.TenantId && s.RestrictLocations,
                cancellationToken);
        Guid[] warehouses = limited
            ? await state.Db.MembershipLocations
                .Where(l => l.MembershipId == membership && l.TenantId == state.TenantId)
                .Select(l => l.WarehouseId)
                .ToArrayAsync(cancellationToken)
            : [];

        return new AccessSnapshot(true, [.. permissions], limited, warehouses, state.Clock.UtcNow);
    }

    /// <summary>What the cache holds: the permissions, the location limit and the moment they were read.</summary>
    internal sealed record AccessSnapshot(
        bool IsActive,
        string[] Permissions,
        bool RestrictLocations,
        Guid[] WarehouseIds,
        DateTimeOffset LoadedAt)
    {
        public TenantAccess ToAccess() => IsActive
            ? new TenantAccess(true, Permissions) { Scope = RestrictLocations ? DataScope.Only(WarehouseIds) : DataScope.All }
            : TenantAccess.None;
    }
}
