using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Application;

/// <summary>
/// Administering the members of the current company: who belongs to it, which roles they hold, and the invitations that are waiting
/// for an answer. Every method works inside <see cref="ErpCore.Infrastructure.Tenancy.TenantContext.Current"/>; a company other than
/// the caller's is a not-found, never a 403 that would confirm it exists.
/// </summary>
internal interface IMemberAdmin
{
    Task<IReadOnlyList<MemberSummary>> ListAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The id and address of everyone who is or was a member of the current company (active or disabled), and nothing else about
    /// them. A pending or revoked invitation is left out: that person never worked in the company.
    /// </summary>
    Task<IReadOnlyList<MemberName>> NamesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Invites an address to the current company with the given roles. A user with a password gets the invitations page to accept on;
    /// somebody without one gets a link bound to this invitation that sets a password and accepts. A revoked invitation of the address is
    /// sent again on its own row, with the new roles. Errors: <c>identity.role_not_found</c>, <c>identity.invitation_pending</c> (an
    /// invitation, expired or not, still waits for an answer: resend it), <c>identity.member_exists</c> (an active or disabled member),
    /// and the location refusals of <see cref="SetScopeAsync"/>.
    /// </summary>
    Task<Result<Guid>> InviteAsync(InviteMemberRequest request, InvitationPages pages, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the roles of one member of the current company. Refuses to change your own roles
    /// (<c>identity.cannot_change_own_roles</c>), to grant a permission you do not hold (<c>identity.cannot_grant_unheld_permission</c>),
    /// to change a member whose access exceeds your own (<c>identity.cannot_manage_higher_member</c>) and to remove the last
    /// administrator (<c>identity.last_admin</c>). Errors: <c>identity.member_not_found</c>, <c>identity.role_not_found</c>.
    /// </summary>
    Task<Result> SetRolesAsync(Guid membershipId, IReadOnlyList<string> roles, Guid actingUserId, CancellationToken cancellationToken);

    /// <summary>
    /// The location limit in effect for one member (GH #620): a holder of every permission is never limited. Errors:
    /// <c>identity.member_not_found</c>.
    /// </summary>
    Task<Result<MemberScope>> GetScopeAsync(Guid membershipId, CancellationToken cancellationToken);

    /// <summary>
    /// Limits one member, invited members included, to the given warehouses, or lifts the limit. A limit with no warehouse leaves
    /// the member with no location. Refuses your own membership (<c>identity.cannot_change_own_scope</c>), a member whose access
    /// exceeds your own (<c>identity.cannot_manage_higher_member</c>), a revoked invitation (<c>identity.invitation_revoked</c>),
    /// a member who holds every permission (<c>identity.member_has_full_access</c>) and a warehouse the company does not have
    /// (<c>identity.warehouse_not_found</c>). Errors: <c>identity.member_not_found</c>.
    /// </summary>
    Task<Result> SetScopeAsync(
        Guid membershipId,
        bool restrictLocations,
        IReadOnlyList<Guid> warehouseIds,
        Guid actingUserId,
        CancellationToken cancellationToken);

    /// <summary>The selling limit saved for one member, null when there is none. Errors: <c>identity.member_not_found</c>.</summary>
    Task<Result<MemberSellingLimit?>> GetSellingLimitAsync(Guid membershipId, CancellationToken cancellationToken);

    /// <summary>
    /// Sets the lowest price one member, invited members included, may sell at, or lifts it with a null <paramref name="limit"/>.
    /// Refuses your own membership (<c>identity.cannot_change_own_selling_limit</c>), a member whose access exceeds your own
    /// (<c>identity.cannot_manage_higher_member</c>), a revoked invitation (<c>identity.invitation_revoked</c>), a limit for a member
    /// who holds every permission (<c>identity.member_has_full_access</c>), a discount that is not 0 to 100 with at most 2 decimals
    /// (<c>identity.max_discount_invalid</c>) and a price list the company does not have or that is its cost list
    /// (<c>identity.price_list_not_found</c>). Errors: <c>identity.member_not_found</c>.
    /// </summary>
    Task<Result> SetSellingLimitAsync(Guid membershipId, MemberSellingLimit? limit, Guid actingUserId, CancellationToken cancellationToken);

    /// <summary>
    /// Disables one member of the current company. Refuses your own membership (<c>identity.cannot_disable_self</c>), a member whose
    /// access exceeds your own (<c>identity.cannot_manage_higher_member</c>), the last
    /// active administrator (<c>identity.last_admin</c>), a revoked invitation (<c>identity.invitation_revoked</c>) and a pending one
    /// (<c>identity.invitation_pending</c>): a disabled membership counts as a former member, so only a member is disabled. The
    /// member's signed-in sessions in this company end in the same transaction; their sessions in other companies stay.
    /// </summary>
    Task<Result> DisableAsync(Guid membershipId, Guid actingUserId, CancellationToken cancellationToken);

    /// <summary>
    /// Ends the signed-in sessions of one member in the current company at once, and nothing else: their sessions in other
    /// companies and their tokens stay. One <c>identity.session</c> audit row, action <c>revoked</c>. Refuses your own membership
    /// (<c>identity.cannot_revoke_own_sessions</c>), a member whose access exceeds your own (<c>identity.cannot_manage_higher_member</c>),
    /// a revoked invitation (<c>identity.invitation_revoked</c>) and a pending one (<c>identity.invitation_pending</c>). Errors:
    /// <c>identity.member_not_found</c>.
    /// </summary>
    Task<Result> RevokeSessionsAsync(Guid membershipId, Guid actingUserId, CancellationToken cancellationToken);

    /// <summary>
    /// Sends a pending invitation of the current company again, expired or not: a new expiry and a new link, so every earlier link stops
    /// working. Errors: <c>identity.member_not_found</c>, <c>identity.invitation_not_pending</c> (answered, revoked or disabled),
    /// <c>identity.cannot_manage_higher_member</c> (the invitation hands over access you do not hold).
    /// </summary>
    Task<Result> ResendInvitationAsync(Guid membershipId, InvitationPages pages, CancellationToken cancellationToken);

    /// <summary>
    /// Withdraws a pending invitation of the current company; its links stop working, and inviting the address again reuses the row.
    /// A member is disabled instead. Errors: <c>identity.member_not_found</c>, <c>identity.invitation_not_pending</c>,
    /// <c>identity.cannot_manage_higher_member</c> (the invitation hands over access you do not hold).
    /// </summary>
    Task<Result> RevokeInvitationAsync(Guid membershipId, CancellationToken cancellationToken);

    /// <summary>The roles of the current company, with their permissions.</summary>
    Task<IReadOnlyList<RoleSummary>> RolesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Creates the account of a worker without email, active at once, with their employee record, and returns the first password,
    /// which can never be read again. All faults are refused at once (<see cref="WorkerFault"/>): the names, the roles (one that
    /// administers the company or its members is for people with an email address), the locations and the limits.
    /// </summary>
    Task<Result<GivenPassword>> CreateWorkerAsync(CreateWorkerRequest request, Guid actingUserId, CancellationToken cancellationToken);

    /// <summary>
    /// Gives a worker a new first password and ends every session and token of theirs. Errors: <c>identity.member_not_found</c>,
    /// <c>identity.cannot_reset_own_password</c>, <c>identity.worker_password_not_allowed</c> (not an account this company made, or
    /// it has an address or another company), <c>identity.member_disabled</c>, <c>identity.cannot_manage_higher_member</c>.
    /// </summary>
    Task<Result<GivenPassword>> GiveFirstPasswordAsync(Guid membershipId, Guid actingUserId, CancellationToken cancellationToken);

    /// <summary>The digits workers of the current company sign in with; null before the first worker.</summary>
    Task<string?> SignInCodeAsync(CancellationToken cancellationToken);

}

/// <summary>A member or invitation of the company; <paramref name="ExpiresAt"/> is set for a pending invitation only.</summary>
internal sealed record MemberSummary(
    Guid MembershipId,
    Guid UserId,
    string Email,
    string Status,
    IReadOnlyList<string> Roles,
    DateTimeOffset? ExpiresAt,
    bool RestrictLocations,
    IReadOnlyList<Guid> WarehouseIds,
    ListedSellingLimit? SellingLimit,
    MemberWorker? Worker = null);

/// <summary>
/// What the member list adds for a worker without email; their sign-in name is <see cref="MemberSummary.Email"/>. The password is
/// still unused while <paramref name="FirstPasswordUnused"/>, and works up to the end of <paramref name="ValidUntil"/>.
/// </summary>
internal sealed record MemberWorker(
    string? PersonName,
    string? PasswordGivenBy,
    DateTimeOffset? PasswordGivenAt,
    bool FirstPasswordUnused,
    DateOnly? ValidUntil,
    bool MayGiveNewPassword);

internal sealed record CreateWorkerRequest(
    string PersonName,
    string UserName,
    IReadOnlyList<string> Roles,
    bool RestrictLocations = false,
    IReadOnlyList<Guid>? WarehouseIds = null,
    MemberSellingLimit? SellingLimit = null);

/// <summary>A first password, answered once. <paramref name="ValidUntil"/> is the last day, in the company's time zone.</summary>
internal sealed record GivenPassword(Guid MembershipId, string PersonName, string SignInName, string FirstPassword, DateOnly ValidUntil);

/// <summary>One thing wrong with a new worker: the field (empty for the company's limits), the code, the sentence and what it names.</summary>
internal sealed record WorkerFault(string Field, string Code, string Message, string? Value = null);

/// <summary>
/// A member's selling limit as the member list shows it. <paramref name="PriceListName"/> names the list of the id, or the company's
/// default list when the id is null; it is null when there is no such list any more. It is sent to a reader of the list who may not
/// read the catalog.
/// </summary>
internal sealed record ListedSellingLimit(Guid? PriceListId, string? PriceListName, string MaxDiscountPercent);

/// <summary>The location limit in effect for a member; no warehouse under a limit means no location.</summary>
internal sealed record MemberScope(bool RestrictLocations, IReadOnlyList<Guid> WarehouseIds);

/// <summary>A member's lowest selling price: a price list (null for the company's default one) less a discount.</summary>
internal sealed record MemberSellingLimit(Guid? PriceListId, decimal MaxDiscountPercent);

internal sealed record MemberName(Guid UserId, string Email);

internal sealed record RoleSummary(Guid Id, string Name, IReadOnlyList<string> Permissions);


internal sealed record InviteMemberRequest(
    string Email,
    IReadOnlyList<string> Roles,
    bool RestrictLocations = false,
    IReadOnlyList<Guid>? WarehouseIds = null);

/// <summary>
/// Where an invitation leads: the page that sets the first password and accepts (for a user without a password) and the page that lists
/// a signed-in user's invitations.
/// </summary>
internal sealed record InvitationPages(Uri Accept, Uri Invitations);
