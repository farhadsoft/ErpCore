using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// The lock of a command that changes the company row, or a set of its members, for the rest of its transaction. It has two parts, always
/// in this order: the gate, an advisory lock on the company, and then the row <c>FOR UPDATE</c>.
///
/// The gate is what makes the queue fair (ERPCO-625). PostgreSQL grants a new <c>FOR SHARE</c> while a row is only share-locked, even with
/// a <c>FOR UPDATE</c> waiting, so a steady stream of postings could keep a closing waiting until it fails. An advisory lock is granted in
/// the order it was asked for: <see cref="ClosingDateLock"/> takes the gate shared, so a posting that comes after a waiting change waits
/// behind it.
/// </summary>
internal static class CompanyRowLock
{
    /// <summary>The gate shared, for a posting. A two-word name keeps the key apart from every other advisory lock of a company.</summary>
    public const string SharedGateSql = "SELECT pg_advisory_xact_lock_shared(hashtextextended('company-row:' || @id::text, 0))";

    /// <summary>The same gate held alone, for a command that must see every posting and let none in, and changes no company row.</summary>
    public const string ExclusiveGateSql = "SELECT pg_advisory_xact_lock(hashtextextended('company-row:' || @id::text, 0))";

    /// <summary>Takes the gate and the row. It is the first lock of the transaction; the row is read after it.</summary>
    public static async Task LockCompanyRowAsync(this IdentityDbContext db, TenantId company, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        _ = await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended('company-row:' || {company.Value}::text, 0))", cancellationToken);
        _ = await db.Database.ExecuteSqlAsync($"SELECT 1 FROM identity.tenants WHERE id = {company.Value} FOR UPDATE", cancellationToken);
    }
}
