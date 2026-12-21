namespace ErpCore.Modules.Identity.Contracts;

/// <summary>
/// The host's own OpenID Connect client. The host is a backend-for-frontend for the SPA: it holds the tokens in an HttpOnly
/// cookie and never hands them to the browser. The Identity module seeds this client; the host signs in through it.
/// </summary>
public static class BffClient
{
    public const string ClientId = "erpcore-bff";

    public const string SignInPath = "/signin-oidc";

    public const string SignOutPath = "/signout-callback-oidc";

    /// <summary>What the host asks for: an identity, the claims it shows, and a refresh token to keep the session alive.</summary>
    public static IReadOnlyList<string> Scopes { get; } = ["openid", "profile", "email", "offline_access"];
}
