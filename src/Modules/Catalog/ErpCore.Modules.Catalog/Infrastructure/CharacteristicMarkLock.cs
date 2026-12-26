using ErpCore.Modules.Catalog.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Catalog.Infrastructure;

/// <summary><see cref="CharacteristicLock"/> as a product's mark takes it: exclusive, so no posting is under way while it changes.</summary>
internal static class CharacteristicMarkLock
{
    public static Task HoldAsync(CatalogDbContext db, TenantId company, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({CharacteristicLock.Key(company)}))", cancellationToken);
}
