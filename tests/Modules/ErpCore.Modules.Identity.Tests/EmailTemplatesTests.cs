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

    [Fact]
    public void The_confirmation_and_reset_messages_have_their_own_subjects_and_the_link()
    {
        var confirm = EmailTemplates.ConfirmEmail("a@example.com", Link);
        var reset = EmailTemplates.ResetPassword("a@example.com", Link);

        Assert.Equal("Confirm your ErpCore account", confirm.Subject);
        Assert.Equal("Reset your ErpCore password", reset.Subject);
        Assert.Contains(Link.AbsoluteUri, confirm.Text, StringComparison.Ordinal);
        Assert.Contains(Link.AbsoluteUri, reset.Text, StringComparison.Ordinal);
    }
}
