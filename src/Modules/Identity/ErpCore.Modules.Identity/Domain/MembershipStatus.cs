namespace ErpCore.Modules.Identity.Domain;

/// <summary>
/// Where a user stands in a company: waiting for an answer to an invitation, a member with access, removed but kept for the history, or
/// an invitation the company withdrew before it was answered. Stored as the member name; the guard trigger of
/// <c>identity.tenant_memberships</c> (<c>RlsSql.GuardMemberships</c>) compares those strings, so renaming a member needs a migration.
/// </summary>
internal enum MembershipStatus
{
    Active,
    Invited,
    Disabled,

    /// <summary>A pending invitation the company withdrew. Only <see cref="Invited"/> becomes it, and it only becomes Invited again.</summary>
    Revoked,
}
