using System.Text;
using System.Text.RegularExpressions;
using ErpCore.Infrastructure.Auditing;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.RateLimiting;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Identity.Application;
using ErpCore.Modules.Identity.Domain;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// Administering the members of the current company. Three rules protect the company itself, and all are checked inside a transaction
/// that locks the company row, so two administrators racing each other cannot both pass: nobody grants a role they do not hold
/// (no privilege escalation), nobody changes a member or an invitation whose access exceeds their own (GH #690), and the last active
/// administrator cannot be removed or disabled (no company without an admin).
/// </summary>
internal sealed partial class MemberAdmin(
    IdentityDbContext db,
    UserManager<AppUser> users,
    TenantContext tenantContext,
    IClock clock,
    IErpEmailSender email,
    HybridCache cache,
    IOptions<InvitationOptions> invitations,
    IAuditSink audit,
    IHttpContextAccessor http,
    HostSessionRevoker sessions,
    IWarehouseQuery warehouses,
    IPriceListQuery priceLists,
    IServiceScopeFactory scopes,
    AuthRateLimits limits) : IMemberAdmin
{
    public async Task<IReadOnlyList<MemberSummary>> ListAsync(CancellationToken cancellationToken)
    {
        var tenant = Current;
        var members = await (
                from membership in db.Memberships
                join user in db.Users on membership.UserId equals user.Id
                where membership.TenantId == tenant
                orderby membership.CreatedAt
                select new { membership.Id, membership.UserId, Email = user.Email ?? user.UserName, membership.Status, membership.ExpiresAt })
            .ToListAsync(cancellationToken);

        var ids = members.Select(member => member.Id).ToList();
        var roleNames = await RolesByMembershipAsync(ids, cancellationToken);
        var scopes = await ScopesAsync(ids, cancellationToken);
        var sellingLimits = await ListedLimitsAsync(ids, cancellationToken);
        var workers = await WorkersAsync(cancellationToken);

        return
        [
            .. members.Select(member => new MemberSummary(
                member.Id.Value,
                member.UserId,
                member.Email ?? string.Empty,
                member.Status.ToString(),
                roleNames.GetValueOrDefault(member.Id, []),
                member.Status == MembershipStatus.Invited ? member.ExpiresAt : null,
                scopes.ContainsKey(member.Id),
                scopes.GetValueOrDefault(member.Id, []),
                sellingLimits.GetValueOrDefault(member.Id),
                workers.GetValueOrDefault(member.UserId))),
        ];
    }

    public async Task<IReadOnlyList<MemberName>> NamesAsync(CancellationToken cancellationToken)
    {
        var tenant = Current;
        var names = await (
                from membership in db.Memberships
                join user in db.Users on membership.UserId equals user.Id
                where membership.TenantId == tenant
                    && (membership.Status == MembershipStatus.Active || membership.Status == MembershipStatus.Disabled)
                orderby membership.CreatedAt
                select new { membership.UserId, Email = user.Email ?? user.UserName })
            .ToListAsync(cancellationToken);

        return [.. names.Select(name => new MemberName(name.UserId, name.Email ?? string.Empty))];
    }

    public async Task<Result<Guid>> InviteAsync(InviteMemberRequest request, InvitationPages pages, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(pages);

        var tenant = Current;
        var address = request.Email.Trim();
        if (address.Length is 0 or > 254 || !Email().IsMatch(address))
        {
            return Result.Failure<Guid>(new Error("identity.invalid_email", "Enter a valid email address."));
        }

        // The account, the membership and its roles are one unit of work: a failure after the user row would otherwise leave an
        // account nobody invited. One invitation at a time per address, so two administrators sending the same address both see the
        // other's row instead of racing an insert.
        // The company lock comes first, as in every other change of a company, so the invitation limits below are true under it.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockCompanyAsync(tenant, cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({address.ToUpperInvariant()}))",
            cancellationToken);

        // What the acting member may hand out is read under the company lock: a demotion that is being saved counts.
        var roles = await db.TenantRoles.Where(role => role.TenantId == tenant && request.Roles.Contains(role.Name)).ToListAsync(cancellationToken);
        if (roles.Count != request.Roles.Distinct(StringComparer.Ordinal).Count())
        {
            return Result.Failure<Guid>(new Error("identity.role_not_found", "One of the roles does not exist in this company."));
        }

        if (tenantContext.UserId is { } actingUserId
            && await UngrantedAsync(roles.Select(role => role.Id).ToList(), tenant, actingUserId, cancellationToken) is { Count: > 0 } unheld)
        {
            return Result.Failure<Guid>(new Error("identity.cannot_grant_unheld_permission", $"You do not hold {string.Join(", ", unheld)} yourself."));
        }

        var shops = (request.WarehouseIds ?? []).Distinct().ToList();
        var fullAccess = await GrantsAllAsync(roles.Select(role => role.Id).ToList(), tenant, cancellationToken);
        if (await ScopeRefusalAsync(request.RestrictLocations, fullAccess, shops, cancellationToken) is { } refused)
        {
            return Result.Failure<Guid>(refused);
        }

        var user = await users.FindByEmailAsync(address);
        var existing = user is null
            ? null
            : await db.Memberships.SingleOrDefaultAsync(m => m.UserId == user.Id && m.TenantId == tenant, cancellationToken);
        // Only a new invitation and one re-sent after a withdrawal email anyone; the other cases are refused below without a send.
        if (existing is null or { Status: MembershipStatus.Revoked }
            && await InvitationLimitAsync(tenant, existing, cancellationToken) is { } limited)
        {
            return Result.Failure<Guid>(limited);
        }

        var isNewUser = user is null;
        user ??= AppUser.Create(address);
        if (isNewUser)
        {
            // No password yet: the invitation link leads to the page that sets one, and the address stays unconfirmed until then.
            var created = await users.CreateAsync(user);
            if (!created.Succeeded)
            {
                return Result.Failure<Guid>(ToError(created));
            }
        }

        var membership = await db.Memberships.SingleOrDefaultAsync(m => m.UserId == user.Id && m.TenantId == tenant, cancellationToken);
        if (membership is null)
        {
            membership = TenantMembership.Invite(user.Id, tenant, tenantContext.UserId, clock.UtcNow, invitations.Value.Lifetime);
            db.Memberships.Add(membership);
        }
        else if (membership.Status == MembershipStatus.Invited)
        {
            // Still waiting for an answer, expired or not: a second invitation would only be a resend without its new expiry.
            return Result.Failure<Guid>(InvitationErrors.Pending);
        }
        else if (!await ReinviteAsync(membership, cancellationToken))
        {
            return Result.Failure<Guid>(new Error("identity.member_exists", "That address already belongs to this company."));
        }

        db.MembershipRoles.AddRange(roles.Select(role => new MembershipRole(tenant, membership.Id, role.Id)));
        if (request.RestrictLocations)
        {
            await WriteScopeAsync(tenant, membership.Id, restrictLocations: true, shops, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync([IdentityAuditEvents.Invitation("sent", membership, tenantContext.UserId, http.HttpContext, clock.UtcNow)], db, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await AccessCache.InvalidateAsync(cache, user.Id, tenant, cancellationToken);

        await SendInvitationAsync(user, membership, pages, cancellationToken);
        return Result.Success(membership.Id.Value);
    }

    public async Task<Result> SetRolesAsync(Guid membershipId, IReadOnlyList<string> roles, Guid actingUserId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(roles);

        var tenant = Current;
        var id = new TenantMembershipId(membershipId);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockCompanyAsync(tenant, cancellationToken);

        var membership = await db.Memberships.SingleOrDefaultAsync(m => m.Id == id && m.TenantId == tenant, cancellationToken);
        if (membership is null)
        {
            return Result.Failure(MemberNotFound);
        }

        if (membership.UserId == actingUserId)
        {
            return Result.Failure(new Error("identity.cannot_change_own_roles", "You cannot change your own roles."));
        }

        if (!await DominatesAsync(actingUserId, id, tenant, cancellationToken))
        {
            return Result.Failure(HigherMember);
        }

        var wanted = await db.TenantRoles.Where(role => role.TenantId == tenant && roles.Contains(role.Name)).ToListAsync(cancellationToken);
        if (wanted.Count != roles.Distinct(StringComparer.Ordinal).Count())
        {
            return Result.Failure(new Error("identity.role_not_found", "One of the roles does not exist in this company."));
        }

        if (await UngrantedAsync(wanted.Select(role => role.Id).ToList(), tenant, actingUserId, cancellationToken) is { Count: > 0 } unheld)
        {
            return Result.Failure(new Error("identity.cannot_grant_unheld_permission", $"You do not hold {string.Join(", ", unheld)} yourself."));
        }

        // A worker's password can be given by any member administrator, so a worker never holds a role that administers.
        var worker = await db.Users
            .Where(user => user.Id == membership.UserId && user.WorkerOfTenantId != null)
            .Select(user => user.UserName)
            .SingleOrDefaultAsync(cancellationToken);
        if (worker is not null && await EmailOnlyRolesAsync(wanted, tenant, cancellationToken) is { Count: > 0 } administering)
        {
            return Result.Failure(new Error(
                "identity.role_needs_email",
                $"{worker}: the roles were not changed. Only a person who signs in with an email address may have the role {string.Join(", ", administering)}. Untick it."));
        }

        var staysAdmin = await GrantsAllAsync(wanted.Select(role => role.Id).ToList(), tenant, cancellationToken);
        if (!staysAdmin && !await AnotherAdminAsync(id, tenant, cancellationToken))
        {
            return Result.Failure(LastAdmin);
        }

        db.MembershipRoles.RemoveRange(db.MembershipRoles.Where(link => link.MembershipId == id));
        db.MembershipRoles.AddRange(wanted.Select(role => new MembershipRole(tenant, id, role.Id)));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await AccessCache.InvalidateAsync(cache, membership.UserId, tenant, cancellationToken);
        return Result.Success();
    }

    public async Task<Result<MemberScope>> GetScopeAsync(Guid membershipId, CancellationToken cancellationToken)
    {
        var tenant = Current;
        var id = new TenantMembershipId(membershipId);
        if (!await db.Memberships.AnyAsync(m => m.Id == id && m.TenantId == tenant, cancellationToken))
        {
            return Result.Failure<MemberScope>(MemberNotFound);
        }

        var scopes = await ScopesAsync([id], cancellationToken);
        return Result.Success(new MemberScope(scopes.ContainsKey(id), scopes.GetValueOrDefault(id, [])));
    }

    public async Task<Result> SetScopeAsync(
        Guid membershipId,
        bool restrictLocations,
        IReadOnlyList<Guid> warehouseIds,
        Guid actingUserId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(warehouseIds);

        var tenant = Current;
        var id = new TenantMembershipId(membershipId);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockCompanyAsync(tenant, cancellationToken);

        var membership = await db.Memberships.SingleOrDefaultAsync(m => m.Id == id && m.TenantId == tenant, cancellationToken);
        if (membership is null)
        {
            return Result.Failure(MemberNotFound);
        }

        if (membership.UserId == actingUserId)
        {
            return Result.Failure(new Error("identity.cannot_change_own_scope", "You cannot change your own locations."));
        }

        if (!await DominatesAsync(actingUserId, id, tenant, cancellationToken))
        {
            return Result.Failure(HigherMember);
        }

        // An invited member is accepted on purpose: a new seller can be limited before the first sign-in. A withdrawn
        // invitation is nobody.
        if (membership.Status == MembershipStatus.Revoked)
        {
            return Result.Failure(InvitationErrors.Revoked);
        }

        var roleIds = await db.MembershipRoles
            .Where(link => link.MembershipId == id && link.TenantId == tenant)
            .Select(link => link.RoleId)
            .ToListAsync(cancellationToken);
        var shops = warehouseIds.Distinct().ToList();
        var fullAccess = await GrantsAllAsync(roleIds, tenant, cancellationToken);
        if (await ScopeRefusalAsync(restrictLocations, fullAccess, shops, cancellationToken) is { } refused)
        {
            return Result.Failure(refused);
        }

        await WriteScopeAsync(tenant, id, restrictLocations, shops, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await AccessCache.InvalidateAsync(cache, membership.UserId, tenant, cancellationToken);
        return Result.Success();
    }

    public async Task<Result<MemberSellingLimit?>> GetSellingLimitAsync(Guid membershipId, CancellationToken cancellationToken)
    {
        var tenant = Current;
        var id = new TenantMembershipId(membershipId);
        if (!await db.Memberships.AnyAsync(m => m.Id == id && m.TenantId == tenant, cancellationToken))
        {
            return Result.Failure<MemberSellingLimit?>(MemberNotFound);
        }

        return Result.Success(await db.MembershipSellingLimits
            .Where(l => l.MembershipId == id && l.TenantId == tenant)
            .Select(l => new MemberSellingLimit(l.PriceListId, l.MaxDiscountPercent))
            .SingleOrDefaultAsync(cancellationToken));
    }

    public async Task<Result> SetSellingLimitAsync(
        Guid membershipId,
        MemberSellingLimit? limit,
        Guid actingUserId,
        CancellationToken cancellationToken)
    {
        var tenant = Current;
        var id = new TenantMembershipId(membershipId);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockCompanyAsync(tenant, cancellationToken);

        var membership = await db.Memberships.SingleOrDefaultAsync(m => m.Id == id && m.TenantId == tenant, cancellationToken);
        if (membership is null)
        {
            return Result.Failure(MemberNotFound);
        }

        if (membership.UserId == actingUserId)
        {
            return Result.Failure(new Error("identity.cannot_change_own_selling_limit", "You cannot change your own selling limit."));
        }

        if (!await DominatesAsync(actingUserId, id, tenant, cancellationToken))
        {
            return Result.Failure(HigherMember);
        }

        // As for the locations: an invited member can be limited before the first sign-in, a withdrawn invitation is nobody.
        if (membership.Status == MembershipStatus.Revoked)
        {
            return Result.Failure(InvitationErrors.Revoked);
        }

        if (limit is not null && await SellingLimitRefusalAsync(id, tenant, limit, cancellationToken) is { } refused)
        {
            return Result.Failure(refused);
        }

        await WriteSellingLimitAsync(tenant, id, limit, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> DisableAsync(Guid membershipId, Guid actingUserId, CancellationToken cancellationToken)
    {
        var tenant = Current;
        var id = new TenantMembershipId(membershipId);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockCompanyAsync(tenant, cancellationToken);

        var membership = await db.Memberships.SingleOrDefaultAsync(m => m.Id == id && m.TenantId == tenant, cancellationToken);
        if (membership is null)
        {
            return Result.Failure(MemberNotFound);
        }

        if (membership.UserId == actingUserId)
        {
            return Result.Failure(new Error("identity.cannot_disable_self", "You cannot remove your own access."));
        }

        if (!await DominatesAsync(actingUserId, id, tenant, cancellationToken))
        {
            return Result.Failure(HigherMember);
        }

        // A withdrawn invitation is nobody's access to remove; only a re-invite brings the row back.
        if (membership.Status == MembershipStatus.Revoked)
        {
            return Result.Failure(InvitationErrors.Revoked);
        }

        // Disabled reads as "was a member" (NamesAsync lists it); an invitation nobody accepted is revoked instead (GH #320).
        if (membership.Status == MembershipStatus.Invited)
        {
            return Result.Failure(InvitationErrors.NotAccepted);
        }

        var adminRoleIds = await db.RolePermissions
            .Where(granted => granted.TenantId == tenant && granted.Permission == TenantAccess.AllPermissions)
            .Select(granted => granted.RoleId)
            .ToListAsync(cancellationToken);
        var isAdmin = await db.MembershipRoles.AnyAsync(
            link => link.MembershipId == id && link.TenantId == tenant && adminRoleIds.Contains(link.RoleId),
            cancellationToken);
        if (isAdmin && !await AnotherAdminAsync(id, tenant, cancellationToken))
        {
            return Result.Failure(LastAdmin);
        }

        // The member's sessions in this company end in the same transaction as the disable (GH #6, Security T78-17): both or
        // neither. Their sessions in other companies stay. No audit row of its own: the membership change is audited.
        await sessions.RevokeMembershipAsync(membership.UserId, tenant, cancellationToken);
        membership.Disable();
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await AccessCache.InvalidateAsync(cache, membership.UserId, tenant, cancellationToken);
        return Result.Success();
    }

    public async Task<Result> RevokeSessionsAsync(Guid membershipId, Guid actingUserId, CancellationToken cancellationToken)
    {
        var tenant = Current;
        var id = new TenantMembershipId(membershipId);

        // The gate of DisableAsync (Security T78-15, T78-16): the company lock, the company filter on the lookup (a membership of
        // another company is the same not-found as an unknown id), self refused, nobody acts on a member who holds more than they
        // do, and only a member (Active or Disabled) has sessions to end. The last-admin rule does not apply: nobody loses access.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockCompanyAsync(tenant, cancellationToken);

        var membership = await db.Memberships.SingleOrDefaultAsync(m => m.Id == id && m.TenantId == tenant, cancellationToken);
        if (membership is null)
        {
            return Result.Failure(MemberNotFound);
        }

        if (membership.UserId == actingUserId)
        {
            return Result.Failure(new Error("identity.cannot_revoke_own_sessions", "You cannot end your own sessions here; sign out instead."));
        }

        if (!await DominatesAsync(actingUserId, id, tenant, cancellationToken))
        {
            return Result.Failure(HigherMember);
        }

        if (membership.Status == MembershipStatus.Revoked)
        {
            return Result.Failure(InvitationErrors.Revoked);
        }

        if (membership.Status == MembershipStatus.Invited)
        {
            return Result.Failure(InvitationErrors.NotAccepted);
        }

        // Company scope only: the user's sessions in other companies and their tokens stay (the row is the only place the host keeps
        // the refresh token). The delete and its audit row commit or roll back together.
        var ended = await sessions.RevokeMembershipAsync(membership.UserId, tenant, cancellationToken);
        await audit.WriteAsync(
            [IdentityAuditEvents.Session("revoked", "membershipId", id.Value, ended, actingUserId, tenant.Value, http.HttpContext, clock.UtcNow)],
            db,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> ResendInvitationAsync(Guid membershipId, InvitationPages pages, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pages);

        var tenant = Current;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockCompanyAsync(tenant, cancellationToken);
        if (await LockedMembershipAsync(new TenantMembershipId(membershipId), tenant, cancellationToken) is not { } membership)
        {
            return Result.Failure(MemberNotFound);
        }

        if (!await CallerDominatesAsync(membership.Id, tenant, cancellationToken))
        {
            return Result.Failure(HigherMember);
        }

        if (membership.Status == MembershipStatus.Invited && await InvitationLimitAsync(tenant, membership, cancellationToken) is { } limited)
        {
            return Result.Failure(limited);
        }

        var resent = membership.Resend(clock.UtcNow, invitations.Value.Lifetime);
        if (resent.IsFailure)
        {
            return resent;
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync([IdentityAuditEvents.Invitation("sent", membership, tenantContext.UserId, http.HttpContext, clock.UtcNow)], db, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await AccessCache.InvalidateAsync(cache, membership.UserId, tenant, cancellationToken);

        var user = await users.FindByIdAsync(membership.UserId.ToString())
            ?? throw new InvalidOperationException("A membership names a user that does not exist.");
        await SendInvitationAsync(user, membership, pages, cancellationToken);
        return Result.Success();
    }

    public async Task<Result> RevokeInvitationAsync(Guid membershipId, CancellationToken cancellationToken)
    {
        var tenant = Current;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockCompanyAsync(tenant, cancellationToken);
        if (await LockedMembershipAsync(new TenantMembershipId(membershipId), tenant, cancellationToken) is not { } membership)
        {
            return Result.Failure(MemberNotFound);
        }

        if (!await CallerDominatesAsync(membership.Id, tenant, cancellationToken))
        {
            return Result.Failure(HigherMember);
        }

        var revoked = membership.Revoke();
        if (revoked.IsFailure)
        {
            return revoked;
        }

        await db.SaveChangesAsync(cancellationToken);
        await audit.WriteAsync([IdentityAuditEvents.Invitation("revoked", membership, tenantContext.UserId, http.HttpContext, clock.UtcNow)], db, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await AccessCache.InvalidateAsync(cache, membership.UserId, tenant, cancellationToken);
        return Result.Success();
    }

    public async Task<IReadOnlyList<RoleSummary>> RolesAsync(CancellationToken cancellationToken)
    {
        var tenant = Current;
        var roles = await db.TenantRoles.Where(role => role.TenantId == tenant).OrderBy(role => role.Name).ToListAsync(cancellationToken);
        var permissions = await db.RolePermissions.Where(granted => granted.TenantId == tenant).ToListAsync(cancellationToken);

        return
        [
            .. roles.Select(role => new RoleSummary(
                role.Id.Value,
                role.Name,
                [.. permissions.Where(granted => granted.RoleId == role.Id).Select(granted => granted.Permission).Order(StringComparer.Ordinal)])),
        ];
    }

    /// <summary>
    /// The membership of the current company, read after its row is locked for the transaction: an accept, a resend and a revoke of one
    /// invitation never interleave. Null for a row of another company, which is a not-found, never a 403.
    /// </summary>
    private async Task<TenantMembership?> LockedMembershipAsync(TenantMembershipId id, TenantId tenant, CancellationToken cancellationToken) =>
        !await InvitationLock.LockAsync(db, id, cancellationToken)
            ? null
            : await db.Memberships.SingleOrDefaultAsync(m => m.Id == id && m.TenantId == tenant, cancellationToken);

    /// <summary>
    /// Sends a withdrawn invitation again, on its own row (the (user, company) pair is unique): a new nonce, a new expiry, the new
    /// inviter, and the roles of this invitation instead of the old ones. A member or a pending invitation is left alone.
    /// </summary>
    private async Task<bool> ReinviteAsync(TenantMembership membership, CancellationToken cancellationToken)
    {
        if (membership.Status != MembershipStatus.Revoked || !await InvitationLock.LockAsync(db, membership.Id, cancellationToken))
        {
            return false;
        }

        await db.Entry(membership).ReloadAsync(cancellationToken);
        if (membership.Reinvite(tenantContext.UserId, clock.UtcNow, invitations.Value.Lifetime).IsFailure)
        {
            return false;
        }

        // The limit of the withdrawn invitation goes with its roles. Saved at once, so that a new limit for the same keys is an
        // insert and not a change to a row being deleted.
        if (await db.MembershipScopes.AnyAsync(s => s.MembershipId == membership.Id && s.TenantId == membership.TenantId, cancellationToken))
        {
            await WriteScopeAsync(membership.TenantId, membership.Id, restrictLocations: false, [], cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }

        // The selling limit stays: without it the member would come back with no lowest price at all.
        db.MembershipRoles.RemoveRange(db.MembershipRoles.Where(link => link.MembershipId == membership.Id));
        return true;
    }

    /// <summary>
    /// Why a location limit cannot be given, or null. The order matters: a member who holds every permission is told that first,
    /// and a warehouse the company does not have is refused also when no limit is asked for.
    /// </summary>
    private async Task<Error?> ScopeRefusalAsync(
        bool restrictLocations,
        bool fullAccess,
        List<Guid> shops,
        CancellationToken cancellationToken)
    {
        if (restrictLocations && fullAccess)
        {
            return new Error("identity.member_has_full_access", "A member with full access cannot be limited to locations.");
        }

        if (shops.Count > 0 && (await warehouses.GetNamesAsync(shops, cancellationToken)).Count != shops.Count)
        {
            return new Error("identity.warehouse_not_found", "One of the warehouses does not exist in this company.");
        }

        return null;
    }

    /// <summary>Replaces the member's location rows; tracked changes only, so each one is audited. The caller saves.</summary>
    private async Task WriteScopeAsync(
        TenantId tenant,
        TenantMembershipId id,
        bool restrictLocations,
        IReadOnlyList<Guid> shops,
        CancellationToken cancellationToken)
    {
        db.MembershipLocations.RemoveRange(
            await db.MembershipLocations.Where(l => l.MembershipId == id && l.TenantId == tenant).ToListAsync(cancellationToken));
        var scope = await db.MembershipScopes.SingleOrDefaultAsync(s => s.MembershipId == id && s.TenantId == tenant, cancellationToken);
        if (!restrictLocations)
        {
            if (scope is not null)
            {
                db.MembershipScopes.Remove(scope);
            }

            return;
        }

        if (scope is null)
        {
            db.MembershipScopes.Add(new MembershipScope(tenant, id, restrictLocations: true));
        }
        else
        {
            scope.RestrictLocations = true;
        }

        db.MembershipLocations.AddRange(shops.Select(shop => new MembershipLocation(tenant, id, shop)));
    }

    /// <summary>Why a selling limit cannot be given, or null.</summary>
    private async Task<Error?> SellingLimitRefusalAsync(
        TenantMembershipId id,
        TenantId tenant,
        MemberSellingLimit limit,
        CancellationToken cancellationToken)
    {
        var roleIds = await db.MembershipRoles
            .Where(link => link.MembershipId == id && link.TenantId == tenant)
            .Select(link => link.RoleId)
            .ToListAsync(cancellationToken);
        if (await GrantsAllAsync(roleIds, tenant, cancellationToken))
        {
            return new Error("identity.member_has_full_access", "A member with full access cannot have a selling limit.");
        }

        if (!MembershipSellingLimit.IsValidPercent(limit.MaxDiscountPercent))
        {
            return new Error("identity.max_discount_invalid", "The largest discount is 0 to 100 with at most 2 decimals.");
        }

        // The query leaves the cost list out, so naming it is the same answer as naming one that does not exist.
        return limit.PriceListId is { } list && await priceLists.FindAsync(list, cancellationToken) is null
            ? new Error("identity.price_list_not_found", "The price list does not exist in this company.")
            : null;
    }

    /// <summary>Writes or removes the member's selling limit; a tracked change, so it is audited. The caller saves.</summary>
    private async Task WriteSellingLimitAsync(
        TenantId tenant,
        TenantMembershipId id,
        MemberSellingLimit? limit,
        CancellationToken cancellationToken)
    {
        var saved = await db.MembershipSellingLimits.SingleOrDefaultAsync(l => l.MembershipId == id && l.TenantId == tenant, cancellationToken);
        if (limit is null)
        {
            if (saved is not null)
            {
                db.MembershipSellingLimits.Remove(saved);
            }
        }
        else if (saved is null)
        {
            db.MembershipSellingLimits.Add(new MembershipSellingLimit(tenant, id, limit.PriceListId, limit.MaxDiscountPercent));
        }
        else
        {
            saved.Change(limit.PriceListId, limit.MaxDiscountPercent);
        }
    }

    /// <summary>
    /// The limit in effect per member, only for those who have one, with their warehouses in order. A holder of every permission
    /// is never limited, so a row they kept from before is left out.
    /// </summary>
    private async Task<Dictionary<TenantMembershipId, IReadOnlyList<Guid>>> ScopesAsync(
        List<TenantMembershipId> memberships,
        CancellationToken cancellationToken)
    {
        var tenant = Current;
        var fullAccess = FullAccessMemberships(tenant);
        var limited = await db.MembershipScopes
            .Where(s => s.TenantId == tenant && s.RestrictLocations && memberships.Contains(s.MembershipId) && !fullAccess.Contains(s.MembershipId))
            .Select(s => s.MembershipId)
            .ToListAsync(cancellationToken);
        var locations = await db.MembershipLocations
            .Where(l => l.TenantId == tenant && limited.Contains(l.MembershipId))
            .ToListAsync(cancellationToken);

        return limited.ToDictionary(
            id => id,
            id => (IReadOnlyList<Guid>) [.. locations.Where(l => l.MembershipId == id).Select(l => l.WarehouseId).Order()]);
    }

    /// <summary>
    /// The selling limit in effect per member, only for those who have one: as with the location limit, a row a holder of every
    /// permission kept from before is left out. The list names are read once, and only when some member has a limit.
    /// </summary>
    private async Task<Dictionary<TenantMembershipId, ListedSellingLimit>> ListedLimitsAsync(
        List<TenantMembershipId> memberships,
        CancellationToken cancellationToken)
    {
        var tenant = Current;
        var fullAccess = FullAccessMemberships(tenant);
        var saved = await db.MembershipSellingLimits
            .AsNoTracking()
            .Where(l => l.TenantId == tenant && memberships.Contains(l.MembershipId) && !fullAccess.Contains(l.MembershipId))
            .ToListAsync(cancellationToken);
        if (saved.Count == 0)
        {
            return [];
        }

        // The query leaves the cost list out, so a limit never names it.
        var lists = await priceLists.ListAsync(cancellationToken);

        return saved.ToDictionary(
            limit => limit.MembershipId,
            limit => new ListedSellingLimit(
                limit.PriceListId,
                lists.FirstOrDefault(list => limit.PriceListId is { } id ? list.Id == id : list.IsDefault)?.Name,
                DecimalText.Format(limit.MaxDiscountPercent)));
    }

    private IQueryable<TenantMembershipId> FullAccessMemberships(TenantId tenant) =>
        from link in db.MembershipRoles
        join granted in db.RolePermissions on link.RoleId equals granted.RoleId
        where link.TenantId == tenant && granted.Permission == TenantAccess.AllPermissions
        select link.MembershipId;

    /// <summary>
    /// Emails the invitation. A user without a password gets a link bound to this invitation (<see cref="InvitationTokenProvider"/>) that
    /// sets the password and accepts in one step; a user who has one gets the invitations page, which needs no token at all.
    /// </summary>
    private async Task SendInvitationAsync(AppUser user, TenantMembership membership, InvitationPages pages, CancellationToken cancellationToken)
    {
        var inviter = tenantContext.UserId is { } inviterId ? await users.FindByIdAsync(inviterId.ToString()) : null;
        var company = await db.Tenants.Where(t => t.Id == membership.TenantId).Select(t => t.Name).SingleAsync(cancellationToken);

        var mustSetPassword = !await users.HasPasswordAsync(user);
        var link = mustSetPassword
            ? new UriBuilder(pages.Accept)
            {
                Query = $"userId={user.Id}&membershipId={membership.Id.Value}&code={WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(await users.GenerateUserTokenAsync(user, InvitationTokenProvider.ProviderName, InvitationTokenProvider.Purpose(membership))))}",
            }.Uri
            : pages.Invitations;

        // Nobody has a language setting yet: the date and the message are written in the fallback culture until they do.
        var validUntil = InvitationExpiryText.Format(
            membership.ExpiresAt ?? throw new InvalidOperationException("A pending invitation has no expiry."),
            invitations.Value.TimeZone,
            InvitationExpiryText.Culture(userCulture: null, companyCulture: null));
        await email.SendInvitationAsync(user.Email!, inviter?.Email, company, link, mustSetPassword, validUntil, cancellationToken);
    }

    private static readonly Error MemberNotFound = new("identity.member_not_found", "This company has no such member.");

    private static readonly Error LastAdmin = new("identity.last_admin", "The company needs at least one active administrator.");

    private static readonly Error HigherMember = new(
        "identity.cannot_manage_higher_member",
        "This member has access you do not hold yourself, so you cannot change it.");

    /// <summary>Permissions of the wanted roles that the acting member does not hold. <c>*</c> holders hold everything.</summary>
    private async Task<IReadOnlyList<string>> UngrantedAsync(
        List<RoleId> roleIds,
        TenantId tenant,
        Guid actingUserId,
        CancellationToken cancellationToken)
    {
        var wanted = await db.RolePermissions
            .Where(granted => granted.TenantId == tenant && roleIds.Contains(granted.RoleId))
            .Select(granted => granted.Permission)
            .Distinct()
            .ToListAsync(cancellationToken);

        return MemberAccess.Ungranted(wanted, await HeldAsync(actingUserId, tenant, cancellationToken));
    }

    /// <summary>The permissions the acting user holds through their active membership of the company; none when it is not active.</summary>
    private Task<List<string>> HeldAsync(Guid actingUserId, TenantId tenant, CancellationToken cancellationToken) =>
        (from link in db.MembershipRoles
         join membership in db.Memberships on link.MembershipId equals membership.Id
         join granted in db.RolePermissions on link.RoleId equals granted.RoleId
         where membership.UserId == actingUserId && membership.TenantId == tenant && membership.Status == MembershipStatus.Active
         select granted.Permission)
        .Distinct()
        .ToListAsync(cancellationToken);

    /// <summary>
    /// Whether the target's current access lies within the acting user's (GH #690). The target's access is that of the roles on its row
    /// whatever its status: a disabled member keeps them for a re-enable, and an invitation hands them over when accepted. Read under the
    /// company lock, so a role change that races this one is seen.
    /// </summary>
    private async Task<bool> DominatesAsync(Guid actingUserId, TenantMembershipId target, TenantId tenant, CancellationToken cancellationToken)
    {
        var targets = await (
                from link in db.MembershipRoles
                join granted in db.RolePermissions on link.RoleId equals granted.RoleId
                where link.MembershipId == target && link.TenantId == tenant
                select granted.Permission)
            .Distinct()
            .ToListAsync(cancellationToken);

        return MemberAccess.Dominates(await HeldAsync(actingUserId, tenant, cancellationToken), targets);
    }

    /// <summary>
    /// <see cref="DominatesAsync"/> for the signed-in caller. Fails closed: an action without one (none today) holds nothing, so it is
    /// refused.
    /// </summary>
    private async Task<bool> CallerDominatesAsync(TenantMembershipId target, TenantId tenant, CancellationToken cancellationToken) =>
        tenantContext.UserId is { } actingUserId && await DominatesAsync(actingUserId, target, tenant, cancellationToken);

    /// <summary>Whether any of the roles grants every permission.</summary>
    private Task<bool> GrantsAllAsync(List<RoleId> roleIds, TenantId tenant, CancellationToken cancellationToken) =>
        db.RolePermissions.AnyAsync(
            granted => granted.TenantId == tenant
                && roleIds.Contains(granted.RoleId)
                && granted.Permission == TenantAccess.AllPermissions,
            cancellationToken);

    /// <summary>Whether an active membership other than <paramref name="membershipId"/> still holds a role that grants everything.</summary>
    private async Task<bool> AnotherAdminAsync(TenantMembershipId membershipId, TenantId tenant, CancellationToken cancellationToken)
    {
        var adminRoleIds = await db.RolePermissions
            .Where(granted => granted.TenantId == tenant && granted.Permission == TenantAccess.AllPermissions)
            .Select(granted => granted.RoleId)
            .ToListAsync(cancellationToken);

        return await (
                from link in db.MembershipRoles
                join membership in db.Memberships on link.MembershipId equals membership.Id
                where link.TenantId == tenant
                    && adminRoleIds.Contains(link.RoleId)
                    && membership.Status == MembershipStatus.Active
                    && membership.Id != membershipId
                select membership.Id)
            .AnyAsync(cancellationToken);
    }

    /// <summary>
    /// Whether one more invitation email from this company is over a limit (<see cref="InvitationOptions"/>), under the company lock.
    /// Every send (invite, resend, re-invite after a withdrawal) sets <c>ExpiresAt</c> to the send time plus the lifetime and no other
    /// change touches it, so the last send of each invitation is <c>ExpiresAt - Lifetime</c>: no table of its own is needed. The derived
    /// time uses today's lifetime: after <c>ExpiryDays</c> is lowered, an invitation sent before goes on counting for up to the difference
    /// in days (29 at most) on top of the window; after it is raised, one drops out of the count that much earlier.
    /// </summary>
    private async Task<Error?> InvitationLimitAsync(TenantId tenant, TenantMembership? membership, CancellationToken cancellationToken)
    {
        var options = invitations.Value;
        var now = clock.UtcNow;
        if (membership?.ExpiresAt is { } expiresAt && expiresAt - options.Lifetime > now - options.RecipientCooldown)
        {
            return InvitationErrors.RecipientCooldown;
        }

        var sentSince = now - TimeSpan.FromDays(1) + options.Lifetime;
        var sentToday = await db.Memberships.CountAsync(m => m.TenantId == tenant && m.ExpiresAt != null && m.ExpiresAt > sentSince, cancellationToken);
        return sentToday >= options.PerCompanyPerDay ? InvitationErrors.CompanyLimit : null;
    }

    /// <summary>Serialises the changes of one company: every role and status change takes this lock for its transaction.</summary>
    private Task LockCompanyAsync(TenantId tenant, CancellationToken cancellationToken) => db.LockCompanyRowAsync(tenant, cancellationToken);

    private async Task<Dictionary<TenantMembershipId, IReadOnlyList<string>>> RolesByMembershipAsync(
        List<TenantMembershipId> memberships,
        CancellationToken cancellationToken)
    {
        var tenant = Current;
        var rows = await (
                from link in db.MembershipRoles
                join role in db.TenantRoles on link.RoleId equals role.Id
                where link.TenantId == tenant && memberships.Contains(link.MembershipId)
                select new { link.MembershipId, role.Name })
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(row => row.MembershipId)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<string>) [.. group.Select(row => row.Name).Order(StringComparer.Ordinal)]);
    }

    private TenantId Current =>
        tenantContext.Current ?? throw new InvalidOperationException("Members are administered inside a company.");

    private static Error ToError(IdentityResult result) =>
        new("identity.invalid_email", string.Join(" ", result.Errors.Select(error => error.Description)));

    [GeneratedRegex("^[^@\\s]+@[^@\\s]+\\.[^@\\s]+$")]
    private static partial Regex Email();
}
