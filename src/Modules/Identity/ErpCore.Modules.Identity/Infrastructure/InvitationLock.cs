using ErpCore.Modules.Identity.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// The database's side of an invitation decision. Every change of a pending invitation (accept, resend, revoke, re-invite) locks its row
/// first, so two of them never interleave, and decides expiry on <c>statement_timestamp()</c>, the clock the guard trigger uses too: the
/// application's clock only computes a new expiry and shows dates.
/// </summary>
internal static class InvitationLock
{
    /// <summary>
    /// Locks the membership row until the transaction ends; false when row-level security hides the row. Plain SQL with no composition,
    /// so <c>FOR UPDATE</c> stays on the outer query; a read and a lock, not a write. It returns no clock: the locking statement's
    /// <c>statement_timestamp()</c> is when its wait began, so a decision on expiry reads <see cref="NowAsync"/> after it.
    /// </summary>
    public static async Task<bool> LockAsync(IdentityDbContext db, TenantMembershipId id, CancellationToken cancellationToken) =>
        (await db.Database
            .SqlQuery<int>($"SELECT 1 AS \"Value\" FROM identity.tenant_memberships WHERE id = {id.Value} FOR UPDATE")
            .ToListAsync(cancellationToken)).Count != 0;

    /// <summary>The database's clock, read in a statement of its own: after <see cref="LockAsync"/>, a time the lock was already held.</summary>
    public static async Task<DateTimeOffset> NowAsync(IdentityDbContext db, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<DateTimeOffset>($"SELECT statement_timestamp() AS \"Value\"").ToListAsync(cancellationToken))[0];
}
