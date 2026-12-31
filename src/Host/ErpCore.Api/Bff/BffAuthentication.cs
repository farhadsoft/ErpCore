using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Hosting;
using ErpCore.Modules.Identity.Contracts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace ErpCore.Api.Bff;

/// <summary>
/// The host's session: an OpenID Connect client of the Identity module's own token server, followed by a small cookie that names a
/// server-side session holding the refresh token. The browser only ever sees the cookie, so an XSS in the SPA cannot read a token,
/// and a revocation needs no browser.
/// </summary>
internal static class BffAuthentication
{
    /// <summary>The readable cookie the SPA copies into the <c>X-XSRF-TOKEN</c> header; the antiforgery cookie itself stays HttpOnly.</summary>
    public const string AntiforgeryCookie = "XSRF-TOKEN";

    /// <summary>
    /// The session cookie's name. Outside Development it carries the <c>__Host-</c> prefix, which binds it to this host, path <c>/</c>
    /// and <c>Secure</c>. Development runs over plain http, where a browser refuses such a cookie, so there it has a plain name.
    /// </summary>
    public const string SecureSessionCookie = "__Host-erpcore";

    public const string DevelopmentSessionCookie = "erpcore-session";

    public const string BackchannelKey = "Identity:Bff:BackchannelBaseUrl";

    /// <summary>
    /// Whether the request authenticates with a bearer token rather than the session cookie: the one test both the scheme selector and
    /// the antiforgery check use, so a request is never read as a bearer by one and as a cookie by the other.
    /// </summary>
    public static bool CarriesBearer(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        // Authentication scheme names are case-insensitive (RFC 9110 section 11.1), and the token validation reads them that way.
        return request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The scheme that authenticates a request before the tenant middleware runs. <c>/mcp</c> accepts a token only, in the
    /// <c>Authorization</c> header, so it is always read as a bearer request: the company membership is then checked for the same
    /// caller the endpoint authorizes.
    /// </summary>
    private static string DefaultScheme(HttpRequest request) =>
        request.Path.StartsWithSegments("/mcp", StringComparison.OrdinalIgnoreCase) || CarriesBearer(request)
            ? AuthSchemes.Bearer
            : AuthSchemes.Bff;

    public static IServiceCollection AddBffSession(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var origin = PublicOrigin.Get(configuration);
        var backchannel = BackchannelBase(configuration);

        // Development is served over http: a browser drops a Secure (or __Host-) cookie there, so the names and policies relax.
        var secureCookies = !environment.IsDevelopment();
        var securePolicy = secureCookies ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;

        services.AddSingleton<BffTokenRefresher>();

        services.AddAuthentication(AuthSchemes.Default)
            .AddPolicyScheme(AuthSchemes.Default, "Bearer token, else the session cookie", options =>
                options.ForwardDefaultSelector = context => DefaultScheme(context.Request))
            .AddCookie(AuthSchemes.Bff, options =>
            {
                options.Cookie.Name = secureCookies ? SecureSessionCookie : DevelopmentSessionCookie;
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = securePolicy;
                // Strict: no cross-site request carries the session, which is the first line of defence the antiforgery token backs up.
                options.Cookie.SameSite = SameSiteMode.Strict;
                options.Cookie.Path = "/";
                options.ExpireTimeSpan = TimeSpan.FromHours(8);
                options.SlidingExpiration = true;
                options.Events.OnRedirectToLogin = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToAccessDenied = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                };
                options.Events.OnValidatePrincipal = context =>
                    context.HttpContext.RequestServices.GetRequiredService<BffTokenRefresher>().ValidateAsync(context);
                options.Events.OnSigningIn = context =>
                {
                    BffTokenRefresher.KeepRefreshOnly(context.Properties);
                    return Task.CompletedTask;
                };
            })
            .AddOpenIdConnect(AuthSchemes.BffOidc, options =>
            {
                options.Authority = origin.GetLeftPart(UriPartial.Authority);
                options.ClientId = BffClient.ClientId;
                // Read here, not at registration: a service graph is built without production configuration for `codegen write`
                // and `--migrate`, and neither signs anybody in. The validator below is what refuses to start.
                options.ClientSecret = BffClientSecret.Read(configuration, environment) ?? string.Empty;
                options.SignInScheme = AuthSchemes.Bff;
                options.CallbackPath = BffClient.SignInPath;
                options.SignedOutCallbackPath = BffClient.SignOutPath;
                options.ResponseType = OpenIdConnectResponseType.Code;
                options.UsePkce = true;
                // The handler puts every token into the session; OnSigningIn below keeps only what a refresh needs.
                options.SaveTokens = true;
                options.MapInboundClaims = false;
                options.GetClaimsFromUserInfoEndpoint = false;
                options.RequireHttpsMetadata = origin.Scheme == Uri.UriSchemeHttps;
                // Discovery, so the handler is free to use PAR: one more round trip the browser would not notice.
                options.PushedAuthorizationBehavior = PushedAuthorizationBehavior.Disable;
                options.TokenValidationParameters.NameClaimType = "name";
                options.Scope.Clear();
                foreach (var scope in BffClient.Scopes)
                {
                    options.Scope.Add(scope);
                }

                options.CorrelationCookie.SameSite = SameSiteMode.Lax;
                options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.Always;
                options.NonceCookie.SameSite = SameSiteMode.Lax;
                options.NonceCookie.SecurePolicy = CookieSecurePolicy.Always;

                options.BackchannelHttpHandler = new BackchannelRewriteHandler(origin, backchannel) { InnerHandler = new HttpClientHandler() };
                options.Events.OnRedirectToIdentityProvider = context =>
                {
                    context.ProtocolMessage.RedirectUri = new Uri(origin, BffClient.SignInPath).AbsoluteUri;
                    return Task.CompletedTask;
                };
                // A sign-in is always a new session id (T78-05, session fixation): left to itself the cookie handler renews the id the
                // request's cookie already names, so a copy of a pre-login cookie would become the signed-in session.
                // A browser without the cookie takes the handler's own path, which stores a new session anyway.
                options.Events.OnTicketReceived = async context =>
                {
                    if (!context.Request.Cookies.ContainsKey(secureCookies ? SecureSessionCookie : DevelopmentSessionCookie))
                    {
                        return;
                    }

                    await BffEndpoints.NewSessionAsync(context.HttpContext, context.Principal!, context.Properties!);
                    context.Response.Redirect(context.ReturnUri ?? "/");
                    context.HandleResponse();
                };
                // The session store measures the company's absolute lifetime from the password (GH #6, T78-08, GH #727), not from this
                // sign-in, which may have needed none: the token server says when in the identity token. A company switch carries the
                // session's properties, and with them this time. The handler drops auth_time from the principal after this event.
                options.Events.OnTokenValidated = context =>
                {
                    if (!long.TryParse(
                        context.Principal?.FindFirst("auth_time")?.Value,
                        System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture,
                        out var seconds))
                    {
                        context.Fail("The identity token does not say when the password was entered.");
                        return Task.CompletedTask;
                    }

                    context.Properties!.Items[AuthSchemes.BffSignedInAtItem] =
                        DateTimeOffset.FromUnixTimeSeconds(seconds).ToString("O", System.Globalization.CultureInfo.InvariantCulture);
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToIdentityProviderForSignOut = context =>
                {
                    context.ProtocolMessage.PostLogoutRedirectUri = new Uri(origin, BffClient.SignOutPath).AbsoluteUri;
                    return Task.CompletedTask;
                };

            });

        // The token server's sign-in (password, first password, invitation, reset) says who is at this browser now: an app session
        // of another account ends with it, or that person would go on working under somebody else's name.
        services.AddOptions<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme)
            .PostConfigure(options =>
            {
                var signingIn = options.Events.OnSigningIn;
                options.Events.OnSigningIn = async context =>
                {
                    await signingIn(context);
                    await BffEndpoints.EndSessionOfAnotherAccountAsync(context.HttpContext, context.Principal!);
                };
            });

        // The cookie carries only a protected ticket naming a session id; the ticket with the refresh token is stored server-side by
        // the Identity module (GH #6), so a logout or a revocation ends the session on the next request.
        services.AddOptions<CookieAuthenticationOptions>(AuthSchemes.Bff)
            .Configure<ITicketStore>((options, store) => options.SessionStore = store);

        // A production host must not start without the secret, but building the graph must not need it either: ValidateOnStart
        // fails at host start (and keeps `codegen write` and `--migrate` working with no secret configured).
        services.AddOptions<OpenIdConnectOptions>(AuthSchemes.BffOidc)
            .Validate<IHostEnvironment>(
                (options, current) => current.IsDevelopment() || !string.IsNullOrEmpty(options.ClientSecret),
                $"{BffClientSecret.ConfigurationKey} is required outside Development.")
            .ValidateOnStart();

        services.AddAntiforgery(options =>
        {
            options.HeaderName = "X-XSRF-TOKEN";
            options.Cookie.Name = secureCookies ? "__Host-erpcore-antiforgery" : "erpcore-antiforgery";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = securePolicy;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.Path = "/";
        });

        return services;
    }

    /// <summary>
    /// Where the host calls its own token server: <c>Identity:Bff:BackchannelBaseUrl</c> when set (compose sets it), else the
    /// address the app actually listens on, which Aspire and the launch profile assign per run.
    /// </summary>
    internal static Uri BackchannelBase(IConfiguration configuration)
    {
        if (configuration[BackchannelKey] is { Length: > 0 } configured)
        {
            return new Uri(configured);
        }

        foreach (var url in (configuration["ASPNETCORE_URLS"] ?? configuration["urls"] ?? string.Empty)
                     .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var normalized = url.Replace("://*", "://localhost", StringComparison.Ordinal)
                .Replace("://+", "://localhost", StringComparison.Ordinal);
            if (Uri.TryCreate(normalized, UriKind.Absolute, out var parsed) && parsed.Port > 0)
            {
                // Loopback in plain http: the process talks to itself, and a development certificate would not be trusted.
                return new UriBuilder(Uri.UriSchemeHttp, "localhost", parsed.Port).Uri;
            }
        }

        return new Uri("http://localhost:8080");
    }
}
