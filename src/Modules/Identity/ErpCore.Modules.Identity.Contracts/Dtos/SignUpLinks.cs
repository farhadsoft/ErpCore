namespace ErpCore.Modules.Identity.Contracts;

/// <summary>The public pages a sign-up may link to: the confirmation, the sign-in and the password reset.</summary>
/// <param name="Language">The language code of the page the person signed up on, for the messages; see <see cref="IAccountService"/>.</param>
public sealed record SignUpLinks(Uri ConfirmEmail, Uri SignIn, Uri ResetPassword, string? Language = null)
{
    public override string ToString() => nameof(SignUpLinks);
}
