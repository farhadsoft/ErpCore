using ErpCore.Modules.Identity.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>Reads the company ids, oldest first; <c>identity.tenants</c> is global, so no company needs to be selected.</summary>
internal sealed class TenantDirectory(IdentityDbContext db) : ITenantDirectory
{
    public async Task<IReadOnlyList<TenantId>> ListAsync(CancellationToken cancellationToken) =>
        await db.Tenants.AsNoTracking().OrderBy(company => company.Id).Select(company => company.Id).ToListAsync(cancellationToken);
}
