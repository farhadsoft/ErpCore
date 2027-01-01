using ErpCore.Infrastructure.Email;
using ErpCore.Modules.Identity.Application;
using System.Net;

namespace ErpCore.Modules.Identity.Tests;

public sealed class EmailTemplatesTests
{
    private static readonly Uri Link = new("https://erpcore.test/Account/ResetPassword?userId=1&code=abc");

    [Theory]
    [InlineData(true, "Qəbul etmək üçün şifrə seçin")]
    [InlineData(false, "Qəbul etmək üçün daxil olun")]
    public void An_invitation_is_in_azerbaijani_with_the_baku_date(bool mustSetPassword, string action)
    {
        var validUntil = InvitationExpiryText.Format(
            new DateTimeOffset(2026, 12, 18, 20, 30, 0, TimeSpan.Zero),
            TimeZoneInfo.FindSystemTimeZoneById("Asia/Baku"),
            InvitationExpiryText.Culture(userCulture: null, companyCulture: null));

        var message = EmailTemplates.Invitation("new@example.com", "boss@example.com", "Acme", Link, mustSetPassword, validUntil);

        // The weekday's place in a long date is the platform's locale data's; the day, the month name and the Baku clock are not.
        Assert.Contains("19 dekabr 2026", validUntil, StringComparison.Ordinal);
        Assert.EndsWith("00:30 (Asia/Baku)", validUntil, StringComparison.Ordinal);

        Assert.Equal("new@example.com", message.To);
        Assert.Equal("boss@example.com sizi ErpCore-da Acme şirkətinə dəvət edib", message.Subject);
        Assert.Equal(
            "boss@example.com sizi ErpCore-da Acme şirkətinə qoşulmağa dəvət edib. "
            + $"Dəvət {validUntil} tarixinə qədər etibarlıdır."
            + $"\n\n{action}: {Link.AbsoluteUri}\n\n"
            + "boss@example.com ünvanını tanımırsınızsa, bu məktuba məhəl qoymayın.\n",
            message.Text);
        var html = WebUtility.HtmlDecode(message.Html);
        Assert.Contains($"Dəvət {validUntil} tarixinə qədər etibarlıdır.", html, StringComparison.Ordinal);
        Assert.Contains(action, html, StringComparison.Ordinal);
    }

    [Fact]
    public void An_invitation_from_an_unknown_member_says_a_colleague_in_azerbaijani()
    {
        var message = EmailTemplates.Invitation("new@example.com", inviterEmail: null, "Acme", Link, mustSetPassword: false, "19 dekabr 2026");

        Assert.Equal("Həmkarınız sizi ErpCore-da Acme şirkətinə dəvət edib", message.Subject);
        Assert.StartsWith("Həmkarınız sizi ErpCore-da Acme şirkətinə qoşulmağa dəvət edib.", message.Text, StringComparison.Ordinal);
        Assert.EndsWith("Göndərəni tanımırsınızsa, bu məktuba məhəl qoymayın.\n", message.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Values_cannot_inject_markup_into_the_html_part()
    {
        const string company = "<script>alert(1)</script>";

        var message = EmailTemplates.Invitation("new@example.com", "boss@example.com", company, Link, mustSetPassword: false, "19 dekabr 2026");

        Assert.DoesNotContain("<script>", message.Html, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;", message.Html, StringComparison.Ordinal);
        Assert.Contains(company, message.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Win a prize at https://evil.example/x", "Win a prize at https: //evil. example/x")]
    [InlineData("www.evil.example", "www. evil. example")]
    [InlineData("Pay at evil-pay.com today", "Pay at evil-pay. com today")]
    [InlineData("HTTP://10.0.0.1", "HTTP: //10. 0. 0. 1")]
    [InlineData("evil。example", "evil。 example")]
    [InlineData("мой-банк.рф", "мой-банк. рф")]
    [InlineData("evil.c\u00ADom", "evil. c\u00ADom")]
    [InlineData("evil.\u00ADcom", "evil. \u00ADcom")]
    [InlineData("evil.\u034F\u200Bcom", "evil. \u034F\u200Bcom")]
    [InlineData("evil.\U0001D41C\U0001D428\U0001D426", "evil. \U0001D41C\U0001D428\U0001D426")]
    public void A_web_address_in_a_company_name_is_broken_apart_in_an_invitation(string company, string shown)
    {
        var message = EmailTemplates.Invitation("new@example.com", "boss@example.com", company, Link, mustSetPassword: false, "19 dekabr 2026");

        Assert.Equal($"boss@example.com sizi ErpCore-da {shown} şirkətinə dəvət edib", message.Subject);
        Assert.StartsWith($"boss@example.com sizi ErpCore-da {shown} şirkətinə qoşulmağa dəvət edib.", message.Text, StringComparison.Ordinal);
        Assert.Contains($"ErpCore-da {shown} şirkətinə", WebUtility.HtmlDecode(message.Html), StringComparison.Ordinal);
        Assert.DoesNotContain(company, message.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Kowalski Sp. z o.o.")]
    [InlineData("Nowak S.A.")]
    [InlineData("Müller GmbH & Co. KG")]
    [InlineData("\"Şəfəq\" MMC.")]
    public void A_company_name_without_a_web_address_is_sent_as_typed(string company)
    {
        var message = EmailTemplates.Invitation("new@example.com", "boss@example.com", company, Link, mustSetPassword: false, "19 dekabr 2026");

        Assert.Equal($"boss@example.com sizi ErpCore-da {company} şirkətinə dəvət edib", message.Subject);
        Assert.Contains($"ErpCore-da {company} şirkətinə", message.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("az", "ErpCore hesabınızı təsdiqləyin", "ErpCore-a xoş gəlmisiniz.",
        "Hesabınızı aktivləşdirmək üçün e-poçt ünvanınızı təsdiqləyin", "Qeydiyyatdan siz keçməmisinizsə, heç nə etməyin.")]
    [InlineData("en", "Confirm your ErpCore account", "Welcome to ErpCore.",
        "Confirm your email address to activate your account", "If you did not sign up, do nothing.")]
    [InlineData(null, "Confirm your ErpCore account", "Welcome to ErpCore.",
        "Confirm your email address to activate your account", "If you did not sign up, do nothing.")]
    public void The_account_confirmation_is_in_the_language_of_the_page(string? language, string subject, string intro, string action, string outro) =>
        AssertOneLink(EmailTemplates.ConfirmEmail("a@example.com", Link, language), subject, intro, action, outro);

    [Theory]
    [InlineData("az", "ErpCore şifrənizi bərpa edin", "Kimsə ErpCore hesabınızın şifrəsini bərpa etməyi istəyib.",
        "Yeni şifrə seçin", "Bunu siz etməmisinizsə, bu məktubu nəzərə almayın: şifrəniz olduğu kimi qalır.")]
    [InlineData("en", "Reset your ErpCore password", "Someone asked to reset the password of your ErpCore account.",
        "Choose a new password", "If this was not you, ignore this message: your password stays as it is.")]
    [InlineData(null, "Reset your ErpCore password", "Someone asked to reset the password of your ErpCore account.",
        "Choose a new password", "If this was not you, ignore this message: your password stays as it is.")]
    public void The_password_reset_is_in_the_language_of_the_page(string? language, string subject, string intro, string action, string outro) =>
        AssertOneLink(EmailTemplates.ResetPassword("a@example.com", Link, language), subject, intro, action, outro);

    [Theory]
    [InlineData("az", "E-poçt ünvanınızla ErpCore hesabı yaratmağa cəhd edilib",
        "ErpCore-da bu e-poçt ünvanı ilə qeydiyyatdan keçməyə cəhd edilib, amma bu ünvana aid hesab artıq var.",
        "Daxil olun", "Şifrəni bərpa edin", "Bunu siz etməmisinizsə, bu məktubu nəzərə almaya bilərsiniz: heç nə dəyişməyib.")]
    [InlineData("en", "Someone tried to create an ErpCore account with your email",
        "A sign-up on ErpCore used this email address, but an account already exists for it.",
        "Sign in", "Reset your password", "If this was not you, nothing has changed and you can ignore this message.")]
    [InlineData(null, "Someone tried to create an ErpCore account with your email",
        "A sign-up on ErpCore used this email address, but an account already exists for it.",
        "Sign in", "Reset your password", "If this was not you, nothing has changed and you can ignore this message.")]
    public void The_account_exists_message_is_in_the_language_of_the_page(
        string? language, string subject, string intro, string signInWords, string resetWords, string outro)
    {
        var signIn = new Uri("https://erpcore.test/Account/Login");
        var reset = new Uri("https://erpcore.test/Account/ForgotPassword");

        var message = EmailTemplates.AccountExists("a@example.com", signIn, reset, language);

        Assert.Equal(subject, message.Subject);
        Assert.Equal($"{intro}\n\n{signInWords}: {signIn.AbsoluteUri}\n{resetWords}: {reset.AbsoluteUri}\n\n{outro}\n", message.Text);
        Assert.Equal(
            $"<p>{intro}</p><p><a href=\"{signIn.AbsoluteUri}\">{signInWords}</a></p>"
            + $"<p><a href=\"{reset.AbsoluteUri}\">{resetWords}</a></p><p>{outro}</p>",
            WebUtility.HtmlDecode(message.Html));
    }

    private static void AssertOneLink(EmailMessage message, string subject, string intro, string action, string outro)
    {
        Assert.Equal(subject, message.Subject);
        Assert.Equal($"{intro}\n\n{action}: {Link.AbsoluteUri}\n\n{outro}\n", message.Text);
        Assert.Equal(
            $"<p>{intro}</p><p><a href=\"{Link.AbsoluteUri}\">{action}</a></p><p>{outro}</p>",
            WebUtility.HtmlDecode(message.Html));
    }
}
