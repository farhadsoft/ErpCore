using ErpCore.Infrastructure.Email;
namespace ErpCore.Modules.Identity.Application;

internal sealed class ErpEmailSender(IEmailTransport transport) : IErpEmailSender
{
    public Task SendConfirmEmailAsync(string to, Uri link, CancellationToken cancellationToken) =>
        transport.SendAsync(EmailTemplates.ConfirmEmail(to, link), cancellationToken);

    public Task SendResetPasswordAsync(string to, Uri link, CancellationToken cancellationToken) =>
        transport.SendAsync(EmailTemplates.ResetPassword(to, link), cancellationToken);

    public Task SendAccountExistsAsync(string to, Uri signInPage, Uri resetPasswordPage, CancellationToken cancellationToken) =>
        transport.SendAsync(EmailTemplates.AccountExists(to, signInPage, resetPasswordPage), cancellationToken);

    public Task SendInvitationAsync(
        string to,
        string? inviterEmail,
        string companyName,
        Uri link,
        bool mustSetPassword,
        string validUntil,
        CancellationToken cancellationToken) =>
        transport.SendAsync(EmailTemplates.Invitation(to, inviterEmail, companyName, link, mustSetPassword, validUntil), cancellationToken);
}
