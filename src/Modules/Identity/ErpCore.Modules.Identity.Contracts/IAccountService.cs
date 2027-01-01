using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Contracts;

/// <summary>Account use cases behind the sign-up, login and recovery pages. Expected failures are <see cref="Error"/> codes, never exceptions.</summary>
/// <remarks>
/// A <c>language</c> is the code of the page the person used. The emails are Azerbaijani for <c>az</c> and English for any other value
/// or none (GH #912).
/// </remarks>
public interface IAccountService
{
    /// <summary>
    /// Creates a company, its first user and the starter roles in one transaction, then emails the confirmation link built from
    /// <paramref name="links"/>. The user becomes the company's Admin.
    /// <para>
    /// The address may already belong to an account. Nothing is created then and the answer is <c>identity.email_taken</c>, which the
    /// sign-up page shows as the same "check your email" answer; the account's owner is emailed a note with the sign-in and reset
    /// links instead, so the form never tells a stranger which addresses exist.
    /// </para>
    /// Errors: <c>identity.invalid_company_name</c>, <c>identity.invalid_country</c>, <c>identity.invalid_currency</c>,
    /// <c>identity.invalid_tax_id</c>, <c>identity.tax_id_required</c>, <c>identity.email_taken</c>, <c>identity.invalid_email</c>, <c>identity.invalid_password</c>.
    /// </summary>
    Task<Result<TenantId>> SignUpAsync(SignUpRequest request, SignUpLinks links, CancellationToken cancellationToken);

    /// <summary>
    /// Signs the user in to the token server's own session (the cookie behind <c>/connect/authorize</c>). <paramref name="name"/> is an
    /// email address or a worker's user name (<see cref="SignInNames"/>); a worker's name without the company code is completed with
    /// the installation's only company's code, otherwise with <paramref name="rememberedCode"/>.
    /// <para>
    /// A worker who still has the first password gets no session: <see cref="SignedIn.OwnPasswordTicket"/> is set instead, for
    /// <see cref="ChooseOwnPasswordAsync"/>.
    /// </para>
    /// Errors: <c>identity.invalid_credentials</c> (also for an unknown name or code and for a locked or throttled account),
    /// <c>identity.email_not_confirmed</c>, <c>identity.first_password_expired</c> (name and password right).
    /// </summary>
    Task<Result<SignedIn>> PasswordSignInAsync(string name, string password, string? rememberedCode, CancellationToken cancellationToken);

    /// <summary>The company code the sign-in page may say this browser remembers: null on an installation with one company.</summary>
    Task<string?> RememberedCodeToShowAsync(string? rememberedCode, CancellationToken cancellationToken);

    /// <summary>The user name a ticket is for, null when the ticket is not good any more.</summary>
    Task<string?> OwnPasswordNameAsync(string? ticket, CancellationToken cancellationToken);

    /// <summary>
    /// Sets a worker's own password in place of the first one and signs them in. A password that may not be used changes nothing and
    /// every fault comes back at once. Errors: <c>identity.first_password_step_expired</c> (the ticket ran out, or the account changed
    /// since), <c>identity.worker_disabled</c>.
    /// </summary>
    Task<Result<OwnPasswordOutcome>> ChooseOwnPasswordAsync(string? ticket, string newPassword, CancellationToken cancellationToken);

    /// <summary>
    /// Confirms an email address from a link and the password chosen at sign-up: the link alone confirms nothing. An address that is
    /// already confirmed is not an error. Errors: <c>identity.invalid_token</c>, <c>identity.not_the_sign_up_password</c>.
    /// </summary>
    Task<Result> ConfirmEmailAsync(Guid userId, string? code, string password, CancellationToken cancellationToken);

    /// <summary>
    /// The address a confirmation link was sent for, so that the pages can show it to whoever holds the link; null when the link
    /// does not verify. A forged or spoiled link learns nothing about any account.
    /// </summary>
    Task<string?> ConfirmationLinkAddressAsync(Guid userId, string? code, CancellationToken cancellationToken);

    /// <summary>
    /// Emails a password reset link to an account that has a password or a confirmed address. Always succeeds: the caller shows the
    /// same answer whether the address exists or is unknown, so the page cannot be used to find out.
    /// </summary>
    Task<Result> RequestPasswordResetAsync(string email, Uri resetPage, string? language, CancellationToken cancellationToken);

    /// <summary>Sets a new password from a reset link. Errors: <c>identity.invalid_token</c>, <c>identity.invalid_password</c>.</summary>
    Task<Result> ResetPasswordAsync(Guid userId, string? code, string newPassword, CancellationToken cancellationToken);

    /// <summary>
    /// Emails a fresh confirmation link to an unconfirmed account. Always succeeds, for the same reason as
    /// <see cref="RequestPasswordResetAsync"/>.
    /// </summary>
    Task<Result> ResendConfirmationAsync(string email, Uri confirmEmailPage, string? language, CancellationToken cancellationToken);

    /// <summary>The invitations waiting for this user, in every company; an expired one is listed and marked, a revoked one is not.</summary>
    Task<IReadOnlyList<PendingInvitation>> ListInvitationsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Accepts one of them: the membership becomes active. Expiry is decided on the database's clock. Errors:
    /// <c>identity.invitation_not_found</c> (not this user's), <c>identity.invitation_expired</c>, <c>identity.invitation_revoked</c>,
    /// <c>identity.invitation_not_pending</c> (already answered or disabled).
    /// </summary>
    /// <remarks>
    /// <paramref name="personName"/>, when not blank, becomes the user's employee record in the inviting company, unless the company
    /// already made one; an unusable name is <c>identity.employee_name_invalid</c> and nothing is accepted.
    /// </remarks>
    Task<Result> AcceptInvitationAsync(Guid invitationId, Guid userId, string? personName, CancellationToken cancellationToken);

    /// <summary>
    /// What an emailed invitation link stands for, or null when it cannot be used, for any of the reasons
    /// <see cref="AcceptInvitationWithPasswordAsync"/> refuses as one: a dead or forged link learns nothing. Changes nothing.
    /// </summary>
    Task<InvitationLinkDetails?> DescribeInvitationLinkAsync(Guid userId, Guid membershipId, string? code, CancellationToken cancellationToken);

    /// <summary>
    /// The emailed link of a user without a password: sets the first password, confirms the address and accepts the invitation in one
    /// transaction, then signs the user in. The token is verified before anything is locked. Every reason a link cannot be used (not
    /// this user's, unknown, expired, revoked, answered, already used, a wrong token, a user who has a password) is the one error
    /// <c>identity.invitation_link_invalid</c>, so the link says nothing about the invitation behind it; a weak password is
    /// <c>identity.invalid_password</c>.
    /// </summary>
    /// <remarks><paramref name="personName"/> as in <see cref="AcceptInvitationAsync"/>.</remarks>
    Task<Result> AcceptInvitationWithPasswordAsync(
        Guid userId, Guid membershipId, string? code, string password, string? personName, CancellationToken cancellationToken);
}
