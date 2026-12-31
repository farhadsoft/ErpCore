using ErpCore.Infrastructure.Email;
namespace ErpCore.Modules.Identity.Application;

internal sealed class ErpEmailSender(IEmailTransport transport, IAccountMailQueue afterAnswer) : IErpEmailSender
{
    public Task SendConfirmEmailAsync(string to, Uri link, string? language, CancellationToken cancellationToken) =>
        Post(EmailTemplates.ConfirmEmail(to, link, language));

    public Task SendResetPasswordAsync(string to, Uri link, string? language, CancellationToken cancellationToken) =>
        Post(EmailTemplates.ResetPassword(to, link, language));

    public Task SendAccountExistsAsync(string to, Uri signInPage, Uri resetPasswordPage, string? language, CancellationToken cancellationToken) =>
        Post(EmailTemplates.AccountExists(to, signInPage, resetPasswordPage, language));

    public Task SendInvitationAsync(
        string to,
        string? inviterEmail,
        string companyName,
        Uri link,
        bool mustSetPassword,
        string validUntil,
        CancellationToken cancellationToken) =>
        transport.SendAsync(EmailTemplates.Invitation(to, inviterEmail, companyName, link, mustSetPassword, validUntil), cancellationToken);

    // The three mails of the anonymous pages leave after the answer (IAccountMail). An invitation is sent in the request, where the
    // administrator who invites learns that it failed.
    private Task Post(EmailMessage message)
    {
        afterAnswer.Post(message);
        return Task.CompletedTask;
    }
}
