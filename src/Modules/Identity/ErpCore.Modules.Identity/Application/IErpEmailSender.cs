namespace ErpCore.Modules.Identity.Application;

/// <summary>
/// The messages the Identity module sends. The links already carry their one-time tokens. A <c>language</c> is the code of the page the
/// person used; an invitation has none, since its reader has used no page.
/// </summary>
internal interface IErpEmailSender
{
    Task SendConfirmEmailAsync(string to, Uri link, string? language, CancellationToken cancellationToken);

    Task SendResetPasswordAsync(string to, Uri link, string? language, CancellationToken cancellationToken);

    /// <summary>
    /// Sent when someone signs up with an address that already has an account: the sign-up page answered as it always does, and the
    /// owner learns that somebody tried, with the links to sign in or to reset the password.
    /// </summary>
    Task SendAccountExistsAsync(string to, Uri signInPage, Uri resetPasswordPage, string? language, CancellationToken cancellationToken);

    /// <param name="mustSetPassword">The invitee has no password yet: the link leads to a page that sets one. Otherwise they sign in.</param>
    /// <param name="validUntil">The expiry, already written for the invitee (<see cref="InvitationExpiryText"/>).</param>
    Task SendInvitationAsync(
        string to,
        string? inviterEmail,
        string companyName,
        Uri link,
        bool mustSetPassword,
        string validUntil,
        CancellationToken cancellationToken);
}
