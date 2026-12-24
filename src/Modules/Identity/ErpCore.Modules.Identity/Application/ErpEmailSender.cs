using ErpCore.Infrastructure.Email;
namespace ErpCore.Modules.Identity.Application;

internal sealed class ErpEmailSender(IEmailTransport transport) : IErpEmailSender
{
    public Task SendConfirmEmailAsync(string to, Uri link, string? language, CancellationToken cancellationToken) =>
        transport.SendAsync(EmailTemplates.ConfirmEmail(to, link, language), cancellationToken);

    public Task SendResetPasswordAsync(string to, Uri link, string? language, CancellationToken cancellationToken) =>
        transport.SendAsync(EmailTemplates.ResetPassword(to, link, language), cancellationToken);

    public Task SendAccountExistsAsync(string to, Uri signInPage, Uri resetPasswordPage, string? language, CancellationToken cancellationToken) =>
        transport.SendAsync(EmailTemplates.AccountExists(to, signInPage, resetPasswordPage, language), cancellationToken);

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
