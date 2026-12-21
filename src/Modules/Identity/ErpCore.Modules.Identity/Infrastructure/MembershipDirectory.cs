using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Application;
using ErpCore.Modules.Identity.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Identity.Infrastructure;

internal sealed class MembershipDirectory(IdentityDbContext db, TenantContext tenantContext) : IMembershipDirectory
{
    public async Task<TenantId?> PickLoginTenantAsync(Guid userId, Guid? requested, CancellationToken cancellationToken)
    {
        // The policy on tenant_memberships admits a user's own rows through app.user_id, which the connection publishes when it opens.
        tenantContext.UserId = userId;
        var memberships = db.Memberships.Where(m => m.UserId == userId && m.Status == MembershipStatus.Active);
        if (requested is { } tenant)
        {
            var wanted = new TenantId(tenant);
            if (await memberships.AnyAsync(m => m.TenantId == wanted, cancellationToken))
            {
                return wanted;
            }
        }

        var oldest = await memberships.OrderBy(m => m.CreatedAt).Select(m => m.TenantId).FirstOrDefaultAsync(cancellationToken);
        return oldest == default ? null : oldest;
    }

    public async Task<int> SessionLifetimeHoursAsync(TenantId tenantId, CancellationToken cancellationToken)
    {
        var hours = await db.Tenants
            .Where(tenant => tenant.Id == tenantId)
            .Select(tenant => (int?)tenant.SessionLifetimeHours)
            .FirstOrDefaultAsync(cancellationToken);
        return hours ?? Tenant.DefaultSessionLifetimeHours;
    }

    public async Task<IReadOnlyList<TenantSummary>> ListTenantsAsync(Guid userId, CancellationToken cancellationToken)
    {
        tenantContext.UserId = userId;
        var tenants = await (
                from membership in db.Memberships
                join tenant in db.Tenants on membership.TenantId equals tenant.Id
                where membership.UserId == userId && membership.Status == MembershipStatus.Active
                orderby tenant.Name
                select new { tenant.Id, tenant.Name })
            .ToListAsync(cancellationToken);

        return [.. tenants.Select(tenant => new TenantSummary(tenant.Id, tenant.Name))];
    }

    public Task<bool> IsActiveAsync(Guid userId, TenantId tenantId, CancellationToken cancellationToken)
    {
        tenantContext.UserId = userId;
        return db.Memberships.AnyAsync(
            m => m.UserId == userId && m.TenantId == tenantId && m.Status == MembershipStatus.Active,
            cancellationToken);
    }
}
