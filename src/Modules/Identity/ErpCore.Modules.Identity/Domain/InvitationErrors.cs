using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Domain;

/// <summary>
/// Why an invitation cannot be answered or changed. The specific reasons reach a signed-in user and an administrator; the emailed link
/// answers every failure with <see cref="LinkInvalid"/>, so a link says nothing about the invitation behind it.
/// </summary>
internal static class InvitationErrors
{
    public static readonly Error Expired = new("identity.invitation_expired", "This invitation has expired. Ask the company to send it again.");

    public static readonly Error Revoked = new("identity.invitation_revoked", "This invitation was withdrawn by the company.");

    public static readonly Error NotPending = new("identity.invitation_not_pending", "This invitation is no longer waiting for an answer.");

    public static readonly Error Pending = new("identity.invitation_pending", "An invitation to this address is already waiting for an answer. Use Resend to send it again.");

    public static readonly Error CompanyLimit = new("identity.invitation_rate_limited", "This company has sent its invitations for today. Try again tomorrow.");

    public static readonly Error RecipientCooldown = new("identity.invitation_rate_limited", "An invitation was emailed to this address a moment ago. Wait before sending it again.");

    public static readonly Error NotAccepted = new(Pending.Code, "This invitation has not been accepted yet. Revoke it instead.");

    public static readonly Error LinkInvalid = new("identity.invitation_link_invalid", "This link is no longer valid. Ask for a new invitation.");
}
