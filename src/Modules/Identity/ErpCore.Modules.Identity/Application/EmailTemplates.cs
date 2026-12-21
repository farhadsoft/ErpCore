using ErpCore.Infrastructure.Email;
using System.Text.Encodings.Web;

namespace ErpCore.Modules.Identity.Application;

/// <summary>
/// The wording of every message. Values reach the HTML through <see cref="HtmlEncoder"/>, so a company name or an email address
/// cannot inject markup; the plain-text part carries them as they are.
/// </summary>
internal static class EmailTemplates
{
    public static EmailMessage ConfirmEmail(string to, Uri link) =>
        Compose(
            to,
            "Confirm your ErpCore account",
            "Welcome to ErpCore.",
            "Confirm your email address to activate your account",
            link,
            "If you did not create this account, ignore this message.");

    public static EmailMessage ResetPassword(string to, Uri link) =>
        Compose(
            to,
            "Reset your ErpCore password",
            "Someone asked to reset the password of your ErpCore account.",
            "Choose a new password",
            link,
            "If this was not you, ignore this message: your password stays as it is.");

    /// <summary>Two links, so the body is built here rather than by <see cref="Compose"/>.</summary>
    public static EmailMessage AccountExists(string to, Uri signInPage, Uri resetPasswordPage)
    {
        var encoder = HtmlEncoder.Default;
        const string subject = "Someone tried to create an ErpCore account with your email";
        const string intro = "A sign-up on ErpCore used this email address, but an account already exists for it.";
        const string signIn = "Sign in";
        const string reset = "Reset your password";

        var text = $"{intro}\n\n{signIn}: {signInPage.AbsoluteUri}\n{reset}: {resetPasswordPage.AbsoluteUri}\n\n"
            + "If this was not you, nothing has changed and you can ignore this message.\n";
        var html = $"<p>{encoder.Encode(intro)}</p>"
            + $"<p><a href=\"{encoder.Encode(signInPage.AbsoluteUri)}\">{signIn}</a></p>"
            + $"<p><a href=\"{encoder.Encode(resetPasswordPage.AbsoluteUri)}\">{reset}</a></p>"
            + "<p>If this was not you, nothing has changed and you can ignore this message.</p>";

        return new EmailMessage(to, subject, text, html);
    }

    /// <summary>
    /// Written in <see cref="InvitationExpiryText.FallbackCulture"/>: nobody has a language setting yet (GH #83 step 4), so there is no
    /// other language to choose.
    /// </summary>
    /// <param name="inviterEmail">Null when the acting member is not known; the message then speaks of a colleague.</param>
    /// <param name="validUntil">The expiry as the invitee reads it (<see cref="InvitationExpiryText"/>).</param>
    public static EmailMessage Invitation(string to, string? inviterEmail, string companyName, Uri link, bool mustSetPassword, string validUntil)
    {
        var inviter = inviterEmail ?? "Həmkarınız";
        var unknownSender = inviterEmail is null ? "Göndərəni" : $"{inviterEmail} ünvanını";
        return Compose(
            to,
            $"{inviter} sizi ErpCore-da {companyName} şirkətinə dəvət edib",
            $"{inviter} sizi ErpCore-da {companyName} şirkətinə qoşulmağa dəvət edib. Dəvət {validUntil} tarixinə qədər etibarlıdır.",
            mustSetPassword ? "Qəbul etmək üçün şifrə seçin" : "Qəbul etmək üçün daxil olun",
            link,
            $"{unknownSender} tanımırsınızsa, bu məktuba məhəl qoymayın.");
    }

    private static EmailMessage Compose(string to, string subject, string intro, string action, Uri link, string outro)
    {
        var text = $"{intro}\n\n{action}: {link.AbsoluteUri}\n\n{outro}\n";
        var encoder = HtmlEncoder.Default;
        var html = $"<p>{encoder.Encode(intro)}</p>"
            + $"<p><a href=\"{encoder.Encode(link.AbsoluteUri)}\">{encoder.Encode(action)}</a></p>"
            + $"<p>{encoder.Encode(outro)}</p>";
        return new EmailMessage(to, subject, text, html);
    }
}
