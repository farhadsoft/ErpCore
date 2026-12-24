using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Catalog.Infrastructure;

/// <summary>
/// The company's price lock: one transaction-scoped advisory lock that the price documents (post, unpost), the single-price route on
/// the product card and the back-dating setting all take before they read what they change, so none of them can interleave. It
/// has its own prefix, distinct from the product tree, the VAT settings and the Ledger.
/// </summary>
internal static class PriceLock
{
    private const string Prefix = "catalog.prices:";

    public static async Task TakeAsync(CatalogDbContext db, TenantId tenantId, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The price lock is taken inside the write's transaction.");
        }

        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext({Prefix + tenantId.Value}))", cancellationToken);
    }
}
