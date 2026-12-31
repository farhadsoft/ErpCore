namespace ErpCore.Infrastructure.Authorization;

/// <summary>
/// Authentication scheme names shared by the host and the modules. <see cref="Bearer"/> is pinned to the OpenIddict validation
/// scheme by a test in the Identity module, so a module can name it without referencing OpenIddict.
/// </summary>
public static class AuthSchemes
{
    /// <summary>The default scheme: a bearer token when the request has an <c>Authorization: Bearer</c> header, or is for <c>/mcp</c>, the BFF cookie otherwise.</summary>
    public const string Default = "erp";

    /// <summary>The cookie of the browser session (the host is a backend-for-frontend for the SPA).</summary>
    public const string Bff = "bff";

    /// <summary>The OpenID Connect client of the host that signs users in against the Identity module's own token server.</summary>
    public const string BffOidc = "bff-oidc";

    /// <summary>Access tokens issued by the Identity module, for machine clients such as MCP.</summary>
    public const string Bearer = "OpenIddict.Validation.AspNetCore";

    /// <summary>
    /// The BFF session's property that holds when the password was entered at the token server (round-trip UTC). Set once per sign-in and
    /// carried by a company switch, so the session store measures the absolute lifetime from it (GH #6, T78-08).
    /// </summary>
    public const string BffSignedInAtItem = "erp.signed_in_at";

    /// <summary>
    /// The request item that holds the key of the session the store read for this request, so a refresh during the request can write
    /// the new token at once. The key is the session's secret id: it stays in the request and is never logged.
    /// </summary>
    public const string BffSessionKeyItem = "erp.session_key";

    /// <summary>
    /// The request item that holds the key of the session a company switch is replacing. The store then ends that session and writes
    /// the new one in one step, and writes nothing if it was already ended (<see cref="SessionEndedException"/>).
    /// </summary>
    public const string BffReplacedSessionItem = "erp.replaced_session_key";
}
