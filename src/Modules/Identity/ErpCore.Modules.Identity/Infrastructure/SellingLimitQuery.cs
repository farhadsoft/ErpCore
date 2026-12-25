using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Identity.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>Reads a member's selling limit straight from its table, never from the access cache: a saved limit holds from the next sale.</summary>
internal sealed class SellingLimitQuery(IdentityDbContext db, ITenantContext tenantContext) : ISellingLimitQuery
{
    public async Task<SellingLimit?> ForUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        // Failing beats answering "no limit" for a caller that lost its company.
        var tenant = tenantContext.Current ?? throw new InvalidOperationException("Reading a selling limit needs a company.");

        // Both filters on purpose: the membership policy also shows the user's rows in other companies.
        return await (
                from membership in db.Memberships
                join limit in db.MembershipSellingLimits on membership.Id equals limit.MembershipId
                where membership.UserId == userId && membership.TenantId == tenant && membership.Status == MembershipStatus.Active
                    && limit.TenantId == tenant
                select new SellingLimit(limit.PriceListId, limit.MaxDiscountPercent))
            .SingleOrDefaultAsync(cancellationToken);
    }
}
