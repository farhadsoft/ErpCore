using System.Globalization;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Domain;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// The host's server-side session store (GH #6). The browser's cookie holds only a protected ticket naming a random session id; the
/// ticket with the refresh token stays here, so logging out (or, later, revoking) ends the session on the next request instead of
/// when the cookie expires. A singleton, as the cookie handler expects; every call opens its own scope, because a row is read
/// before any company is known and belongs to no request's unit of work.
/// </summary>
internal sealed partial class HostSessionStore(
    IServiceScopeFactory scopes,
    IDataProtectionProvider protection,
    IClock clock,
    ILogger<HostSessionStore> logger) : ITicketStore
{
    /// <summary>The cookie's own lifetime (<c>BffAuthentication</c>), for a ticket that arrives without one.</summary>
    private static readonly TimeSpan DefaultLifetime = TimeSpan.FromHours(8);

    /// <summary>The most sessions one user keeps: the next sign-in ends the oldest (Security T78-11).</summary>
    internal const int MaxSessionsPerUser = 20;

    /// <summary>The most rows one sweep statement deletes, so the sweep never holds a long lock on the table.</summary>
    internal const int SweepBatchSize = 1000;

    /// <summary>When the unreadable-ticket warning was last written, in <see cref="IClock"/> ticks: at most one line a minute.</summary>
    private long _lastUnreadableWarningTicks;

    public Task<string> StoreAsync(AuthenticationTicket ticket) => StoreAsync(ticket, CancellationToken.None);

    /// <summary>
    /// Writes a new session under a new id. In one transaction, serialized per user by an advisory lock, it also ends that user's
    /// oldest sessions beyond <see cref="MaxSessionsPerUser"/>, so scripted sign-ins cannot grow the table without bound. A ticket
    /// larger than <see cref="HostSessionCodec.MaxTicketBytes"/> is refused before anything is written.
    /// The row's absolute end is the sign-in time the ticket carries plus the lifetime of the ticket's company, read under a share
    /// lock so a lifetime change that commits meanwhile recomputes this row too; the sliding expiry never passes it (T78-08).
    /// </summary>
    public Task<string> StoreAsync(AuthenticationTicket ticket, CancellationToken cancellationToken) =>
        StoreReplacingAsync(ticket, replacedKey: null, cancellationToken);

    /// <summary>
    /// The cookie handler's write. During a company switch (<see cref="AuthSchemes.BffReplacedSessionItem"/>) the new session takes
    /// the old one's place in one transaction, under the user's lock: a password reset or an ended session that deleted the old row
    /// meanwhile is not undone by the switch (GH #1732).
    /// </summary>
    public Task<string> StoreAsync(AuthenticationTicket ticket, HttpContext httpContext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        return StoreReplacingAsync(ticket, httpContext.Items[AuthSchemes.BffReplacedSessionItem] as string, cancellationToken);
    }

    private async Task<string> StoreReplacingAsync(AuthenticationTicket ticket, string? replacedKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ticket);

        var sessionId = HostSessionCodec.NewId();
        var userId = UserOf(ticket);
        var protectedTicket = HostSessionCodec.Protect(HostSessionCodec.ProtectorFor(protection, sessionId), ticket);
        if (protectedTicket.Length > HostSessionCodec.MaxTicketBytes)
        {
            throw new InvalidOperationException(
                $"A host session ticket of {protectedTicket.Length} bytes is over the {HostSessionCodec.MaxTicketBytes}-byte limit; no session was stored.");
        }

        var id = HostSessionCodec.Hash(sessionId);
        var now = clock.UtcNow;
        var tenantId = TenantOf(ticket);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // Lock order, the same on every path (Reviewer, PR 2): the company row first, then the user's advisory lock, then the rows.
        // A member route holds the company row FOR UPDATE and then takes the user lock (HostSessionRevoker), so reading the lifetime
        // after the user lock would wait on the company while holding the user: a 40P01 deadlock with a revoke or a disable.
        var lifetimeHours = await LifetimeHoursAsync(db, tenantId, cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext({userId.ToString()}))", cancellationToken);
        if (replacedKey is not null)
        {
            var replaced = HostSessionCodec.Hash(replacedKey);
            if (await db.HostSessions.Where(session => session.Id == replaced && session.UserId == userId).ExecuteDeleteAsync(cancellationToken) == 0)
            {
                throw new SessionEndedException();
            }
        }

        var signedInAt = SignedInAtOf(ticket, now);
        var absoluteExpiresAt = signedInAt.AddHours(lifetimeHours);
        var expiresAt = ExpiryOf(ticket);
        db.HostSessions.Add(new HostSessionTicket(
            id,
            userId,
            tenantId,
            protectedTicket,
            now,
            signedInAt,
            absoluteExpiresAt,
            expiresAt < absoluteExpiresAt ? expiresAt : absoluteExpiresAt,
            TokenExpiryOf(ticket)));
        await db.SaveChangesAsync(cancellationToken);
        await db.HostSessions
            .Where(session => session.UserId == userId && session.Id != id && !db.HostSessions
                .Where(kept => kept.UserId == userId && kept.Id != id)
                .OrderByDescending(kept => kept.CreatedAt)
                .ThenByDescending(kept => kept.Id)
                .Take(MaxSessionsPerUser - 1)
                .Select(kept => kept.Id)
                .Contains(session.Id))
            .ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return sessionId;
    }

    public Task RenewAsync(string key, AuthenticationTicket ticket) => RenewAsync(key, ticket, CancellationToken.None);

    /// <summary>
    /// Updates a session that still exists and never creates one: a session that was signed out or revoked while this request ran
    /// stays ended, instead of coming back with the ticket the request read before. One statement, and monotonic: it writes only a
    /// ticket whose access token expiry is not older than the stored one, so a request that read the session before a parallel
    /// refresh cannot store the rotated-away refresh token last (Security T78-09). The user and the company are written once, when the
    /// session is stored: a ticket of another user or another company changes nothing (N78-A), because a new sign-in and a company
    /// switch both store a new session under a new id.
    /// The sliding expiry stops at the row's absolute end (T78-08): activity never keeps a session past its company's lifetime.
    /// </summary>
    public async Task RenewAsync(string key, AuthenticationTicket ticket, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(ticket);

        var id = HostSessionCodec.Hash(key);
        var userId = UserOf(ticket);
        var tenantId = TenantOf(ticket);
        var protectedTicket = HostSessionCodec.Protect(HostSessionCodec.ProtectorFor(protection, key), ticket);
        var expiresAt = ExpiryOf(ticket);
        var tokenExpiresAt = TokenExpiryOf(ticket);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await db.HostSessions
            .Where(session => session.Id == id
                && session.UserId == userId
                && session.TenantId == tenantId
                && (session.TokenExpiresAt == null || (tokenExpiresAt != null && session.TokenExpiresAt <= tokenExpiresAt)))
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(session => session.Ticket, protectedTicket)
                    .SetProperty(session => session.ExpiresAt, session => session.AbsoluteExpiresAt < expiresAt ? session.AbsoluteExpiresAt : expiresAt)
                    .SetProperty(session => session.TokenExpiresAt, tokenExpiresAt),
                cancellationToken);
    }

    public Task<AuthenticationTicket?> RetrieveAsync(string key) => RetrieveAsync(key, CancellationToken.None);

    /// <summary>The cookie handler's read: it leaves the key with the request (<see cref="AuthSchemes.BffSessionKeyItem"/>).</summary>
    public Task<AuthenticationTicket?> RetrieveAsync(string key, HttpContext httpContext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        // A session that a company switch is replacing is gone for the rest of that request: the handler that signs the new one in
        // must store a new session, not renew this one.
        if (httpContext.Items[AuthSchemes.BffReplacedSessionItem] as string == key)
        {
            return Task.FromResult<AuthenticationTicket?>(null);
        }

        httpContext.Items[AuthSchemes.BffSessionKeyItem] = key;
        return RetrieveAsync(key, cancellationToken);
    }

    /// <summary>
    /// The ticket of a live session, or null: no key (no query at all), no row, a row past its expiry (deleted), or a ticket that
    /// does not open. The last is kept, not deleted (Security T78-10): a key-ring fault, such as a wrong certificate after a deploy,
    /// must not end every session for good; fixing the ring brings them back, and the sweep removes the row at its expiry. Only the
    /// decrypt is guarded: a database error reaches the caller as one.
    /// </summary>
    public async Task<AuthenticationTicket?> RetrieveAsync(string key, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(key))
        {
            return null;
        }

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var id = HostSessionCodec.Hash(key);
        var row = await db.HostSessions.AsNoTracking()
            .Where(session => session.Id == id)
            .Select(session => new { session.Ticket, session.ExpiresAt, session.UserId, session.TenantId })
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        if (row.ExpiresAt <= clock.UtcNow)
        {
            await DeleteAsync(db, id, cancellationToken);
            return null;
        }

        if (HostSessionCodec.TryUnprotect(HostSessionCodec.ProtectorFor(protection, key), row.Ticket, out var failure) is not { } ticket)
        {
            WarnUnreadable(failure);
            return null;
        }

        // The row's filter columns must name the ticket's own user and company (Security N78-B): a row edited in the database, or a
        // ticket that somehow reached another row, signs nobody in. Kept like an unreadable row.
        if (!Guid.TryParse(ticket.Principal.FindFirst(ErpClaims.Subject)?.Value, out var subject) || subject != row.UserId)
        {
            WarnUnreadable("UserMismatch");
            return null;
        }

        if (TenantOf(ticket) != row.TenantId)
        {
            WarnUnreadable("CompanyMismatch");
            return null;
        }

        return ticket;
    }

    public Task RemoveAsync(string key) => RemoveAsync(key, CancellationToken.None);

    /// <summary>
    /// The cookie handler's removal. The session that a company switch is replacing stays until <c>StoreAsync</c> ends it together
    /// with writing the new one.
    /// </summary>
    public Task RemoveAsync(string key, HttpContext httpContext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        return httpContext.Items[AuthSchemes.BffReplacedSessionItem] as string == key
            ? Task.CompletedTask
            : RemoveAsync(key, cancellationToken);
    }

    public async Task RemoveAsync(string key, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(key))
        {
            return;
        }

        await using var scope = scopes.CreateAsyncScope();
        await DeleteAsync(scope.ServiceProvider.GetRequiredService<IdentityDbContext>(), HostSessionCodec.Hash(key), cancellationToken);
    }

    /// <summary>Deletes every session past its expiry: the hourly sweep, for the sessions nobody came back to.</summary>
    public Task<int> DeleteExpiredAsync(CancellationToken cancellationToken) => DeleteExpiredAsync(SweepBatchSize, cancellationToken);

    /// <summary>The sweep in statements of at most <paramref name="batchSize"/> rows, until a statement finds fewer.</summary>
    internal async Task<int> DeleteExpiredAsync(int batchSize, CancellationToken cancellationToken)
    {
        var total = 0;
        while (true)
        {
            var deleted = await DeleteExpiredBatchAsync(batchSize, cancellationToken);
            total += deleted;
            if (deleted < batchSize)
            {
                return total;
            }
        }
    }

    /// <summary>One sweep statement: the oldest expired rows, at most <paramref name="batchSize"/> of them.</summary>
    internal async Task<int> DeleteExpiredBatchAsync(int batchSize, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var now = clock.UtcNow;
        return await db.HostSessions
            .Where(session => db.HostSessions
                .Where(expired => expired.ExpiresAt <= now)
                .OrderBy(expired => expired.ExpiresAt)
                .Take(batchSize)
                .Select(expired => expired.Id)
                .Contains(session.Id))
            .ExecuteDeleteAsync(cancellationToken);
    }

    // A bulk delete: the row is a credential the audit capture skips anyway, and a delete of a row that is already gone is no error.
    private static Task<int> DeleteAsync(IdentityDbContext db, string id, CancellationToken cancellationToken) =>
        db.HostSessions.Where(session => session.Id == id).ExecuteDeleteAsync(cancellationToken);

    /// <summary>One warning a minute at most, on the store's clock: a broken key ring fails every request, not one.</summary>
    private void WarnUnreadable(string? failure)
    {
        var now = clock.UtcNow.UtcTicks;
        var last = Interlocked.Read(ref _lastUnreadableWarningTicks);
        if (now - last >= TimeSpan.TicksPerMinute && Interlocked.CompareExchange(ref _lastUnreadableWarningTicks, now, last) == last)
        {
            LogUnreadableTicket(logger, failure ?? "Unknown");
        }
    }

    private static Guid UserOf(AuthenticationTicket ticket) =>
        Guid.TryParse(ticket.Principal.FindFirst(ErpClaims.Subject)?.Value, out var userId)
            ? userId
            : throw new InvalidOperationException("A host session ticket has no user (sub) claim.");

    private static Guid? TenantOf(AuthenticationTicket ticket) =>
        Guid.TryParse(ticket.Principal.FindFirst(ErpClaims.TenantId)?.Value, out var tenantId) ? tenantId : null;

    /// <summary>
    /// The sign-in time the ticket carries (<see cref="AuthSchemes.BffSignedInAtItem"/>), never later than now; a ticket without one
    /// signs in now. The host sets it on every sign-in and a company switch carries it, so a switch never restarts the lifetime.
    /// </summary>
    private static DateTimeOffset SignedInAtOf(AuthenticationTicket ticket, DateTimeOffset now) =>
        ticket.Properties.Items.TryGetValue(AuthSchemes.BffSignedInAtItem, out var value)
        && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var signedInAt)
        && signedInAt.ToUniversalTime() <= now
            ? signedInAt.ToUniversalTime()
            : now;

    /// <summary>
    /// The session lifetime of a company in hours, under a share lock on its row; the default for a session in no company, or in a
    /// company that is not there.
    /// </summary>
    private static async Task<int> LifetimeHoursAsync(IdentityDbContext db, Guid? tenantId, CancellationToken cancellationToken)
    {
        if (tenantId is not { } company)
        {
            return Tenant.DefaultSessionLifetimeHours;
        }

        var hours = await db.Database
            .SqlQuery<int>($"SELECT session_lifetime_hours AS \"Value\" FROM identity.tenants WHERE id = {company} FOR SHARE")
            .ToListAsync(cancellationToken);
        return hours is [var lifetime] ? lifetime : Tenant.DefaultSessionLifetimeHours;
    }

    /// <summary>
    /// Now plus the ticket's own lifetime, on the store's clock: the row's expiry is compared with that clock, so it is also measured
    /// with it, never with whichever clock the cookie handler stamped the ticket by.
    /// </summary>
    private DateTimeOffset ExpiryOf(AuthenticationTicket ticket) =>
        clock.UtcNow.Add(ticket.Properties is { IssuedUtc: { } issued, ExpiresUtc: { } expires } && expires > issued
            ? expires - issued
            : DefaultLifetime);

    /// <summary>The access token expiry the BFF keeps in the ticket (<c>expires_at</c>, round-trip format), in UTC.</summary>
    private static DateTimeOffset? TokenExpiryOf(AuthenticationTicket ticket) =>
        DateTimeOffset.TryParse(
            ticket.Properties.GetTokenValue("expires_at"),
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out var expiresAt)
            ? expiresAt.ToUniversalTime()
            : null;

    // No session id, no key, no user, no exception message: the exception type only. Written at most once a minute.
    [LoggerMessage(EventId = 7801, Level = LogLevel.Warning, Message = "A stored host session could not be used ({Failure}: key ring changed, value damaged or row edited); the request is not signed in and the session is kept until it expires. Further failures in the next minute are not logged.")]
    private static partial void LogUnreadableTicket(ILogger logger, string failure);
}
