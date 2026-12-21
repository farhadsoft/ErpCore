using System.Security.Cryptography;
using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Domain;

/// <summary>
/// A user's place in a company; one user can have several. The table is tenant-owned, but its policy
/// (<c>RlsSql.EnableForUserOrTenant</c>) also admits a user's own rows, so a user can list their companies before choosing one.
/// <para>
/// A pending invitation (<see cref="MembershipStatus.Invited"/>) always carries <see cref="ExpiresAt"/> and <see cref="InvitationNonce"/>
/// (the CHECK constraint <c>ck_tenant_memberships_invitation</c>). Whether it has expired is decided on the database's clock: the caller
/// passes the time it read from the database, and the guard trigger refuses an expired acceptance on its own.
/// </para>
/// </summary>
internal sealed class TenantMembership : ITenantOwned
{
    private const int NonceLength = 32;

    // EF Core materializes the entity through this constructor and the private setters.
    private TenantMembership()
    {
    }

    public TenantMembership(Guid userId, TenantId tenantId, MembershipStatus status, Guid? invitedByUserId, DateTimeOffset createdAt)
    {
        Id = TenantMembershipId.New();
        UserId = userId;
        TenantId = tenantId;
        Status = status;
        InvitedByUserId = invitedByUserId;
        CreatedAt = createdAt;
    }

    public TenantMembershipId Id { get; private set; }

    public Guid UserId { get; private set; }

    public TenantId TenantId { get; private set; }

    public MembershipStatus Status { get; private set; }

    public Guid? InvitedByUserId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>When the invitation stops being acceptable. Set for every pending invitation and kept afterwards for the history.</summary>
    public DateTimeOffset? ExpiresAt { get; private set; }

    /// <summary>
    /// The random value the emailed link is bound to. Sending the invitation again replaces it and revoking clears it, so every earlier
    /// link stops working.
    /// </summary>
    [Sensitive]
    public byte[]? InvitationNonce { get; private set; }

    /// <summary>A pending invitation, acceptable until <paramref name="now"/> plus <paramref name="lifetime"/>.</summary>
    public static TenantMembership Invite(Guid userId, TenantId tenantId, Guid? invitedByUserId, DateTimeOffset now, TimeSpan lifetime)
    {
        var membership = new TenantMembership(userId, tenantId, MembershipStatus.Invited, invitedByUserId, now);
        membership.Renew(now, lifetime);
        return membership;
    }

    /// <summary>The company removed this member's access; the row stays for the history.</summary>
    public void Disable() => Status = MembershipStatus.Disabled;

    /// <summary>Whether the invitation can be accepted at <paramref name="now"/>, the database's clock.</summary>
    public Result EnsureAcceptable(DateTimeOffset now) =>
        Status switch
        {
            MembershipStatus.Revoked => Result.Failure(InvitationErrors.Revoked),
            not MembershipStatus.Invited => Result.Failure(InvitationErrors.NotPending),
            _ when ExpiresAt > now => Result.Success(),
            _ => Result.Failure(InvitationErrors.Expired),
        };

    /// <summary>The invited user accepted: they are a member from now on. Only the status changes, as the guard trigger demands.</summary>
    public Result Accept(DateTimeOffset now)
    {
        var acceptable = EnsureAcceptable(now);
        if (acceptable.IsSuccess)
        {
            Status = MembershipStatus.Active;
        }

        return acceptable;
    }

    /// <summary>The same invitation sent again: a new expiry and a new nonce, so the links sent before stop working.</summary>
    public Result Resend(DateTimeOffset now, TimeSpan lifetime)
    {
        if (Status != MembershipStatus.Invited)
        {
            return Result.Failure(InvitationErrors.NotPending);
        }

        Renew(now, lifetime);
        return Result.Success();
    }

    /// <summary>The company withdraws a pending invitation; its links stop working. A member is disabled instead.</summary>
    public Result Revoke()
    {
        if (Status != MembershipStatus.Invited)
        {
            return Result.Failure(InvitationErrors.NotPending);
        }

        Status = MembershipStatus.Revoked;
        InvitationNonce = null;
        return Result.Success();
    }

    /// <summary>A withdrawn invitation sent again, on the same row: the unique (user, company) pair allows no second one.</summary>
    public Result Reinvite(Guid? invitedByUserId, DateTimeOffset now, TimeSpan lifetime)
    {
        if (Status != MembershipStatus.Revoked)
        {
            return Result.Failure(InvitationErrors.NotPending);
        }

        Status = MembershipStatus.Invited;
        InvitedByUserId = invitedByUserId;
        Renew(now, lifetime);
        return Result.Success();
    }

    // PostgreSQL keeps microseconds: the expiry is cut to them here, so the value a link is bound to is the value read back later.
    private void Renew(DateTimeOffset now, TimeSpan lifetime)
    {
        var expiresAt = now + lifetime;
        ExpiresAt = expiresAt.AddTicks(-(expiresAt.Ticks % TimeSpan.TicksPerMicrosecond));
        InvitationNonce = RandomNumberGenerator.GetBytes(NonceLength);
    }
}
