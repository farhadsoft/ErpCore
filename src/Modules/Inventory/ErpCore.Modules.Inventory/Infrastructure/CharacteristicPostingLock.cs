using ErpCore.Modules.Catalog.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary><see cref="CharacteristicLock"/> as stock takes it: shared by a posting, exclusive by the company switch.</summary>
internal static class CharacteristicPostingLock
{
    public static Task HoldForPostingAsync(InventoryDbContext db, TenantId company, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock_shared(hashtext({CharacteristicLock.Key(company)}))", cancellationToken);

    public static Task HoldForSwitchAsync(InventoryDbContext db, TenantId company, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({CharacteristicLock.Key(company)}))", cancellationToken);
}
