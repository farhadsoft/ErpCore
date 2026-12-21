namespace ErpCore.Modules.Identity.Contracts;

/// <summary>The public pages a sign-up may link to: the confirmation, the sign-in and the password reset.</summary>
public sealed record SignUpLinks(Uri ConfirmEmail, Uri SignIn, Uri ResetPassword)
{
    public override string ToString() => nameof(SignUpLinks);
}
