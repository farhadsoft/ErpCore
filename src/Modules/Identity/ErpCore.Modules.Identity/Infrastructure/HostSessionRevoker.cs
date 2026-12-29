using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// Ends host sessions (GH #6) and recomputes a company's session ends when its lifetime changes (T78-08), on the caller's own
/// <see cref="IdentityDbContext"/>, so each statement joins the caller's open transaction:
/// the change that ends the sessions (a disabled member, a revoke, a password reset) and the delete commit or roll back together
/// (Security T78-17). Scoped, unlike <see cref="HostSessionStore"/>, which is a singleton with a scope of its own per call.
/// <c>identity.bff_sessions</c> has no row-level security, so the company filter in <see cref="RevokeMembershipAsync"/> is the only
/// thing that keeps a company's revoke inside that company (Security T78-15): every statement names the user and the company.
/// <para>
/// Lock order (Security C1, Reviewer PR 2), the same on every path: the company row (<c>identity.tenants</c>), then the user's
/// advisory lock, then the user's session rows. A member route takes the company row FOR UPDATE (<c>MemberAdmin.LockCompanyAsync</c>)
/// and then the user lock here; <see cref="HostSessionStore"/> reads the company's lifetime FOR SHARE before it takes the same user
/// lock and then inserts a row and deletes the user's oldest; a lifetime change locks the company row FOR UPDATE before it
/// recomputes the rows. So a revoke, a disable, a lifetime change and a sign-in of one user queue on those locks in one order
/// instead of a 40P01 deadlock. The password reset takes the user lock, then the session rows, then OpenIddict's authorization and token
/// rows. The OpenIddict stores resolve the same scoped <see cref="IdentityDbContext"/> (<c>UseDbContext&lt;IdentityDbContext&gt;</c>),
/// so their revokes run inside the caller's transaction too and roll back with it.
/// </para>
/// </summary>
internal sealed class HostSessionRevoker(
    IdentityDbContext db,
    IOpenIddictAuthorizationManager authorizations,
    IOpenIddictTokenManager tokens)
{
    /// <summary>
    /// Deletes the sessions of one user in one company and nothing else: the user's sessions in other companies, and their
    /// authorizations and tokens, stay. The row is the only place the host keeps the refresh token, so the session ends with it.
    /// Returns the number of sessions ended.
    /// </summary>
    public async Task<int> RevokeMembershipAsync(Guid userId, TenantId tenant, CancellationToken cancellationToken)
    {
        var tenantId = tenant.Value;
        await LockUserAsync(userId, cancellationToken);
        return await db.HostSessions
            .Where(session => session.UserId == userId && session.TenantId == tenantId)
            .ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>
    /// Ends every session of the user in every company, then revokes their authorizations and tokens, in that order, so access
    /// ends before the tokens are cleared. Only a password reset calls it (Security T78-18): the user's own, or a new first password
    /// that a company's administrator gives a worker whose account that company made and who belongs to no other (ERPCO-782). No
    /// other company route may, and never a lockout, which anybody's failed attempts can trigger. Returns the number of host
    /// sessions ended.
    /// </summary>
    public async Task<int> RevokeUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        await LockUserAsync(userId, cancellationToken);
        var ended = await db.HostSessions.Where(session => session.UserId == userId).ExecuteDeleteAsync(cancellationToken);

        var subject = userId.ToString();
        await authorizations.RevokeBySubjectAsync(subject, cancellationToken);
        await tokens.RevokeBySubjectAsync(subject, cancellationToken);
        return ended;
    }

    /// <summary>
    /// Recomputes the absolute end of every session in one company after its lifetime changed (T78-08), from each row's sign-in time:
    /// a shorter lifetime also pulls the sliding expiry in, so a session already past the new end is refused on its next request and
    /// swept; a longer one lets the next renewal slide further. Sessions in other companies, and in none, keep theirs. Returns the
    /// number of sessions recomputed.
    /// </summary>
    public Task<int> ApplyLifetimeAsync(TenantId tenant, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        var tenantId = tenant.Value;
        return db.HostSessions
            .Where(session => session.TenantId == tenantId)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(session => session.AbsoluteExpiresAt, session => session.SignedInAt + lifetime)
                    .SetProperty(
                        session => session.ExpiresAt,
                        session => session.SignedInAt + lifetime < session.ExpiresAt ? session.SignedInAt + lifetime : session.ExpiresAt),
                cancellationToken);
    }

    /// <summary>The per-user lock of <see cref="HostSessionStore"/>, held until the caller's transaction ends.</summary>
    private Task<int> LockUserAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext({userId.ToString()}))", cancellationToken);
}
