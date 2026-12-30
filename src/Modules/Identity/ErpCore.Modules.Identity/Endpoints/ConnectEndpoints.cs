using System.Globalization;
using System.Security.Claims;
using ErpCore.Infrastructure.Auditing;
using ErpCore.Infrastructure.RateLimiting;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Audit.Contracts;
using ErpCore.Modules.Identity.Application;
using ErpCore.Modules.Identity.Domain;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace ErpCore.Modules.Identity.Endpoints;

/// <summary>
/// The OpenID Connect endpoints the host's client talks to. OpenIddict validates every request and issues the tokens; the code
/// here decides who is signed in, which company the tokens belong to, and whether the membership still allows it.
/// </summary>
internal static class ConnectEndpoints
{
    /// <summary>
    /// The user's security stamp when the code or refresh token was issued. It goes into no token the client can read (no
    /// destination); OpenIddict keeps it inside its own codes and refresh tokens, and the exchange refuses one whose stamp is no longer
    /// the user's, so a password reset (or any later stamp change) ends every session.
    /// </summary>
    internal const string SecurityStampClaim = "erpcore_security_stamp";

    /// <summary>
    /// The item of the login cookie that holds when the password was entered, in Unix seconds. It reaches the host as
    /// <c>auth_time</c> of the identity token.
    /// </summary>
    internal const string PasswordTimeItem = "erpcore.password_at";

    public static IEndpointRouteBuilder MapConnectEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapMethods("/connect/authorize", [HttpMethods.Get, HttpMethods.Post], AuthorizeAsync);
        app.MapPost("/connect/token", TokenAsync);
        app.MapMethods("/connect/endsession", [HttpMethods.Get, HttpMethods.Post], EndSessionAsync);

        return app;
    }

    /// <summary>
    /// Signs the user in for the host: it redirects to the login page when the server has no session yet, and otherwise issues a
    /// code for the company the login belongs to.
    /// </summary>
    private static async Task<IResult> AuthorizeAsync(
        HttpContext context,
        [FromServices] UserManager<AppUser> users,
        [FromServices] IMembershipDirectory memberships,
        [FromServices] IClock clock)
    {
        var request = context.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("The authorize request cannot be retrieved.");

        var authentication = await context.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        if (!authentication.Succeeded || authentication.Principal is null)
        {
            if (request.Prompt == PromptValues.None)
            {
                return Forbid(Errors.LoginRequired, "The user is not signed in.");
            }

            return Results.Challenge(
                new AuthenticationProperties { RedirectUri = context.Request.PathBase + context.Request.Path + context.Request.QueryString },
                [IdentityConstants.ApplicationScheme]);
        }

        var user = await users.GetUserAsync(authentication.Principal);
        if (user is null)
        {
            return Forbid(Errors.AccessDenied, "The signed-in user no longer exists.");
        }

        var tenant = await memberships.PickLoginTenantAsync(
            user.Id,
            Guid.TryParse(request["tenant_id"].ToString(), out var requested) ? requested : null,
            context.RequestAborted);
        if (tenant is null)
        {
            return Forbid(Errors.AccessDenied, "No active company membership.");
        }

        // The company's absolute session lifetime counts from the password (GH #6, T78-08, GH #727): once it has passed, the login
        // cookie must not sign the host in again without one, or the cap would end in a silent new session. The cookie's own age does
        // not tell: each account page renews it. A cookie that does not say when the password was entered asks for it again.
        var lifetime = TimeSpan.FromHours(await memberships.SessionLifetimeHoursAsync(tenant.Value, context.RequestAborted));
        if (PasswordTime(authentication.Properties) is not { } passwordAt || passwordAt + lifetime <= clock.UtcNow)
        {
            if (request.Prompt == PromptValues.None)
            {
                return Forbid(Errors.LoginRequired, "The sign-in is older than the company's session lifetime.");
            }

            await context.SignOutAsync(IdentityConstants.ApplicationScheme);
            return Results.Challenge(
                new AuthenticationProperties { RedirectUri = context.Request.PathBase + context.Request.Path + context.Request.QueryString },
                [IdentityConstants.ApplicationScheme]);
        }

        var principal = BuildPrincipal(user, tenant.Value, await users.GetSecurityStampAsync(user));
        principal.SetClaim(Claims.AuthenticationTime, passwordAt.ToUnixTimeSeconds());
        principal.SetScopes(request.GetScopes());
        SetDestinations(principal);

        return Results.SignIn(principal, properties: null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    /// <summary>
    /// Exchanges a code or a refresh token for new tokens, for the company the token belongs to (or the one the refresh names).
    /// The membership is read from the database on every exchange, so disabling a member ends their access at the next refresh.
    /// </summary>
    private static async Task<IResult> TokenAsync(
        HttpContext context,
        [FromServices] UserManager<AppUser> users,
        [FromServices] IMembershipDirectory memberships,
        [FromServices] AuthRateLimits limits,
        [FromServices] IAuditTrail audit,
        [FromServices] HybridCache cache,
        [FromServices] IOptions<SessionAuditOptions> auditOptions,
        [FromServices] IServiceScopeFactory scopes)
    {
        var request = context.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("The token request cannot be retrieved.");

        switch (request.GrantType)
        {
            case GrantTypes.ClientCredentials:
                return Results.SignIn(
                    MachinePrincipal(request.ClientId ?? string.Empty),
                    properties: null,
                    OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);

            case GrantTypes.AuthorizationCode:
            case GrantTypes.RefreshToken:
                return await ExchangeAsync(context, request, users, memberships, limits, audit, cache, auditOptions, scopes);

            default:
                return Forbid(Errors.UnsupportedGrantType, "The specified grant type is not supported.");
        }
    }

    private static async Task<IResult> ExchangeAsync(
        HttpContext context,
        OpenIddictRequest request,
        UserManager<AppUser> users,
        IMembershipDirectory memberships,
        AuthRateLimits limits,
        IAuditTrail audit,
        HybridCache cache,
        IOptions<SessionAuditOptions> auditOptions,
        IServiceScopeFactory scopes)
    {
        // OpenIddict has already validated the code or the refresh token and its client.
        var authentication = await context.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        if (!authentication.Succeeded || authentication.Principal?.GetClaim(ErpClaims.Subject) is not { } subject || !Guid.TryParse(subject, out var userId))
        {
            await RecordAsync(audit, context, "refresh_denied", actorUserId: null, authentication.Principal is { } broken ? Tenant(broken) : null, "invalid_grant", context.RequestAborted);
            return Forbid(Errors.InvalidGrant, "The token is no longer valid.");
        }

        if (request.GrantType == GrantTypes.RefreshToken && !AuthRateLimits.TryAcquire(limits.RefreshLimiter, subject))
        {
            // A limiter-rejected request writes nothing: the limit itself is the noise bound.
            return RateLimited();
        }

        var user = await users.FindByIdAsync(subject);
        if (user is null || await users.IsLockedOutAsync(user) || !user.MaySignIn || user.MustChangePassword)
        {
            await RecordAsync(audit, context, "refresh_denied", userId, Tenant(authentication.Principal), "user_invalid", context.RequestAborted);
            return Forbid(Errors.InvalidGrant, "The token is no longer valid.");
        }

        // A code or refresh token issued before the password was reset (or before any other stamp change) is refused, and so is one
        // without a stamp: tokens issued before this check existed sign in again once.
        var stamp = await users.GetSecurityStampAsync(user);
        if (authentication.Principal.GetClaim(SecurityStampClaim) is not { Length: > 0 } issuedStamp
            || !string.Equals(issuedStamp, stamp, StringComparison.Ordinal))
        {
            await RecordAsync(audit, context, "refresh_denied", userId, Tenant(authentication.Principal), "security_stamp_changed", context.RequestAborted);
            return Forbid(Errors.InvalidGrant, "The token is no longer valid.");
        }

        // A refresh may ask for another company of the same user, which is how the host switches tenancy; otherwise the tenant
        // the token was issued for stays.
        var requestedTenant = Guid.TryParse(request["tenant_id"].ToString(), out var requested) ? requested : (Guid?)null;
        var tokenTenant = Tenant(authentication.Principal);
        var tenant = request.GrantType == GrantTypes.RefreshToken && requestedTenant is { } switched
            ? new TenantId(switched)
            : tokenTenant;
        if (tenant is null || !await memberships.IsActiveAsync(user.Id, tenant.Value, context.RequestAborted))
        {
            // The row belongs to the company the token was issued for, never to the one the request names: the caller chooses that
            // id, and a row under it would land in a company the user may not belong to. The company asked for is a field of the row.
            var asked = requestedTenant is { } other && other != tokenTenant?.Value
                ? new AuditFieldChange("requestedTenantId", null, other.ToString())
                : null;
            await RecordAsync(audit, context, "refresh_denied", userId, tokenTenant, "membership_inactive", context.RequestAborted, asked);
            return Forbid(Errors.InvalidGrant, "The membership for the requested company is not active.");
        }

        // The security event of the exchange: a code grant is a login, a refresh naming another company is a switch, and an ordinary
        // refresh writes at most one row per dedupe window. A failed write fails the exchange (fail-closed).
        if (request.GrantType == GrantTypes.AuthorizationCode)
        {
            await RecordAsync(audit, context, "login", userId, tenant, reason: null, context.RequestAborted);
        }
        else if (requestedTenant is { } target && tokenTenant is { } origin && target != origin.Value)
        {
            await RecordAsync(audit, context, "company_switch", userId, tenant, reason: null, context.RequestAborted);
        }
        else
        {
            await RefreshEventAsync(scopes, cache, auditOptions.Value, context, userId, tenant.Value, context.RequestAborted);
        }

        var principal = BuildPrincipal(user, tenant.Value, stamp);

        // The password time goes from the code to every token of the grant.
        if (authentication.Principal.FindFirst(Claims.AuthenticationTime) is { } passwordTime)
        {
            ((ClaimsIdentity)principal.Identity!).AddClaim(passwordTime.Clone());
        }

        principal.SetScopes(authentication.Principal.GetScopes());
        SetDestinations(principal);

        return Results.SignIn(principal, properties: null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    /// <summary>One security-event row: the reason when there is one, and the network fields every event carries.</summary>
    private static Task RecordAsync(IAuditTrail audit, HttpContext context, string action, Guid? actorUserId, TenantId? tenant, string? reason, CancellationToken cancellationToken, AuditFieldChange? extra = null) =>
        audit.RecordAsync("identity.session", action, Details(context, reason, extra), actorUserId, tenant, cancellationToken);

    private static string Details(HttpContext? context, string? reason, AuditFieldChange? extra = null)
    {
        var changes = new List<AuditFieldChange>();
        if (reason is not null)
        {
            changes.Add(new AuditFieldChange("reason", null, reason));
        }

        if (extra is not null)
        {
            changes.Add(extra);
        }

        changes.AddRange(AuditNetwork.Fields(context));
        return AuditChanges.Serialize(changes);
    }

    /// <summary>A refresh writes at most one row per user and company inside the dedupe window; the cache hit is the silence.</summary>
    private static async Task RefreshEventAsync(IServiceScopeFactory scopes, HybridCache cache, SessionAuditOptions options, HttpContext context, Guid userId, TenantId tenant, CancellationToken cancellationToken)
    {
        // The row is built here, inside the request, and written through a scope of the factory's own: the cache may run the factory
        // where the HTTP context does not flow, or on after this request ends, so it holds neither the context nor the request's
        // DbContext.
        var details = Details(context, reason: null);
        var window = TimeSpan.FromSeconds(options.RefreshDedupeSeconds);
        await cache.GetOrCreateAsync(
            $"audit:refresh:{userId}:{tenant.Value}",
            (scopes, details, userId, tenant),
            static async (state, ct) =>
            {
                await using var scope = state.scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IAuditTrail>().RecordAsync("identity.session", "token_refresh", state.details, state.userId, state.tenant, ct);
                return true;
            },
            new HybridCacheEntryOptions { Expiration = window, LocalCacheExpiration = window },
            cancellationToken: cancellationToken);
    }

    /// <summary>Clears the token server's own session, then lets OpenIddict end the OpenID Connect session with the client.</summary>
    private static async Task<IResult> EndSessionAsync(
        HttpContext context,
        [FromServices] SignInManager<AppUser> signInManager)
    {
        var request = context.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("The end-session request cannot be retrieved.");

        await signInManager.SignOutAsync();
        return Results.SignOut(
            new AuthenticationProperties { RedirectUri = request.PostLogoutRedirectUri },
            [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
    }

    private static ClaimsPrincipal BuildPrincipal(AppUser user, TenantId tenant, string stamp)
    {
        var identity = new ClaimsIdentity(
            OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
            Claims.Name,
            Claims.Role);

        identity.AddClaim(new Claim(ErpClaims.Subject, user.Id.ToString()));
        identity.AddClaim(new Claim(ErpClaims.TenantId, tenant.Value.ToString()));
        identity.AddClaim(new Claim(SecurityStampClaim, stamp));
        if (!string.IsNullOrEmpty(user.Email))
        {
            identity.AddClaim(new Claim(Claims.Email, user.Email));
        }

        // A worker without email is named by their user name.
        identity.AddClaim(new Claim(Claims.Name, user.SignInName));

        return new ClaimsPrincipal(identity);
    }

    private static ClaimsPrincipal MachinePrincipal(string subject)
    {
        var identity = new ClaimsIdentity(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme, Claims.Name, Claims.Role);
        identity.AddClaim(new Claim(ErpClaims.Subject, subject));
        return new ClaimsPrincipal(identity);
    }

    private static DateTimeOffset? PasswordTime(AuthenticationProperties? properties) =>
        properties?.Items.TryGetValue(PasswordTimeItem, out var value) == true
        && long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : null;

    /// <summary>
    /// Where each claim goes. The subject and the company go into both tokens because the host builds its cookie's principal from
    /// the identity token. The security stamp goes into neither. No permission claim is stored: permissions are read from the database, so a change applies at once.
    /// </summary>
    private static void SetDestinations(ClaimsPrincipal principal)
    {
        var identityScopes = principal.HasScope(Scopes.Email) || principal.HasScope(Scopes.Profile);
        foreach (var claim in principal.Claims)
        {
            claim.SetDestinations(claim.Type switch
            {
                ErpClaims.Subject or ErpClaims.TenantId => [Destinations.AccessToken, Destinations.IdentityToken],
                SecurityStampClaim => [],
                Claims.AuthenticationTime => [Destinations.IdentityToken],
                Claims.Email or Claims.Name => identityScopes
                    ? [Destinations.AccessToken, Destinations.IdentityToken]
                    : [Destinations.AccessToken],
                _ => [Destinations.AccessToken],
            });
        }
    }

    private static TenantId? Tenant(ClaimsPrincipal principal) =>
        Guid.TryParse(principal.GetClaim(ErpClaims.TenantId), out var tenant) ? new TenantId(tenant) : null;

    private static IResult Forbid(string error, string description) =>
        Results.Forbid(
            new AuthenticationProperties(new Dictionary<string, string?>
            {
                [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
                [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description,
            }),
            [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);

    private static IResult RateLimited() =>
        Results.Problem(statusCode: StatusCodes.Status429TooManyRequests, title: "Too many attempts", detail: "Too many attempts. Try again later.");
}
