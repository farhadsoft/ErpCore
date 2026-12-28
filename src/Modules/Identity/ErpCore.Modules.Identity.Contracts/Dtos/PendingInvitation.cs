namespace ErpCore.Modules.Identity.Contracts;

/// <summary>
/// An invitation a user has not answered yet: the company, the roles it gives (stored names), who invited them, and until when it can be accepted, already written for the
/// reader in the instance's invitation time zone (<paramref name="ValidUntil"/>). <paramref name="IsExpired"/> is decided on the
/// database's clock; an expired invitation is listed so the user knows to ask for a new one, but cannot be accepted.
/// </summary>
public sealed record PendingInvitation(
    Guid MembershipId,
    string CompanyName,
    IReadOnlyList<string> Roles,
    string InvitedBy,
    string ValidUntil,
    bool IsExpired);
