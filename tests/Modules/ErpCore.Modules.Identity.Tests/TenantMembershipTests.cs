using ErpCore.Modules.Identity.Domain;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Tests;

/// <summary>
/// The states of an invitation. The time passed in is the database's clock, read by the caller under the row lock; these tests pass it
/// directly because the rule is the comparison, not where the time came from.
/// </summary>
public sealed class TenantMembershipTests
{
    private static readonly DateTimeOffset SentAt = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);

    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(14);

    [Fact]
    public void An_invitation_is_acceptable_until_its_expiry_and_not_at_it()
    {
        var invitation = NewInvitation();
        var expiresAt = invitation.ExpiresAt!.Value;

        Assert.Equal(SentAt + Lifetime, expiresAt);
        Assert.Equal("identity.invitation_expired", invitation.Accept(expiresAt).Error?.Code);
        Assert.Equal(MembershipStatus.Invited, invitation.Status);

        Assert.True(invitation.Accept(expiresAt.AddTicks(-TimeSpan.TicksPerMicrosecond)).IsSuccess);
        Assert.Equal(MembershipStatus.Active, invitation.Status);
    }

    [Fact]
    public void An_answered_or_withdrawn_invitation_names_why_it_cannot_be_accepted()
    {
        var accepted = NewInvitation();
        Assert.True(accepted.Accept(SentAt).IsSuccess);
        Assert.Equal("identity.invitation_not_pending", accepted.Accept(SentAt).Error?.Code);

        var revoked = NewInvitation();
        Assert.True(revoked.Revoke().IsSuccess);
        Assert.Equal("identity.invitation_revoked", revoked.Accept(SentAt).Error?.Code);
        Assert.Equal(MembershipStatus.Revoked, revoked.Status);
    }

    [Fact]
    public void Sending_again_replaces_the_expiry_and_the_nonce()
    {
        var invitation = NewInvitation();
        var nonce = invitation.InvitationNonce!;
        var later = SentAt.AddDays(20);

        Assert.True(invitation.Resend(later, Lifetime).IsSuccess);

        Assert.Equal(later + Lifetime, invitation.ExpiresAt);
        Assert.Equal(32, invitation.InvitationNonce!.Length);
        Assert.NotEqual(nonce, invitation.InvitationNonce);
        Assert.True(invitation.Accept(later.AddDays(1)).IsSuccess);
    }

    [Fact]
    public void Only_a_pending_invitation_is_sent_again_or_revoked_and_only_a_revoked_one_is_reinvited()
    {
        var member = NewInvitation();
        Assert.True(member.Accept(SentAt).IsSuccess);
        Assert.Equal("identity.invitation_not_pending", member.Resend(SentAt, Lifetime).Error?.Code);
        Assert.Equal("identity.invitation_not_pending", member.Revoke().Error?.Code);
        Assert.Equal("identity.invitation_not_pending", member.Reinvite(null, SentAt, Lifetime).Error?.Code);
        Assert.Equal(MembershipStatus.Active, member.Status);

        var revoked = NewInvitation();
        Assert.True(revoked.Revoke().IsSuccess);
        Assert.Null(revoked.InvitationNonce);
        Assert.Equal("identity.invitation_not_pending", revoked.Resend(SentAt, Lifetime).Error?.Code);

        var admin = Guid.NewGuid();
        var later = SentAt.AddDays(30);
        Assert.True(revoked.Reinvite(admin, later, Lifetime).IsSuccess);
        Assert.Equal(MembershipStatus.Invited, revoked.Status);
        Assert.Equal(admin, revoked.InvitedByUserId);
        Assert.Equal(later + Lifetime, revoked.ExpiresAt);
        Assert.NotNull(revoked.InvitationNonce);
    }

    [Fact]
    public void The_expiry_keeps_only_what_the_database_keeps()
    {
        // PostgreSQL stores microseconds: a link bound to the expiry must match the value read back.
        var invitation = TenantMembership.Invite(Guid.NewGuid(), TenantId.New(), null, SentAt.AddTicks(7), Lifetime);

        Assert.Equal(SentAt + Lifetime, invitation.ExpiresAt);
    }

    private static TenantMembership NewInvitation() => TenantMembership.Invite(Guid.NewGuid(), TenantId.New(), Guid.NewGuid(), SentAt, Lifetime);
}
