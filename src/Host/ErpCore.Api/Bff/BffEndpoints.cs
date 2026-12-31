using ErpCore.Infrastructure.Auditing;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Audit.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Text.Json;

namespace ErpCore.Api.Bff;

/// <summary>The three endpoints the SPA needs: start a login, read who is signed in (and get an antiforgery token), end the session.</summary>
internal static class BffEndpoints
{
    public static IEndpointRouteBuilder MapBffEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app.MapGroup("/bff");

        group.MapGet("/login", Login).AllowAnonymous();
        group.MapGet("/user", UserAsync).RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = AuthSchemes.Bff });
        group.MapPost("/logout", LogoutAsync).RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = AuthSchemes.Bff });
        group.MapPost("/tenant", SwitchTenantAsync).RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = AuthSchemes.Bff });

        return app;
    }

    /// <summary>Starts the login, and comes back to <paramref name="returnUrl"/> when it succeeds. Only a path inside the app is accepted.</summary>
    private static IResult Login(HttpContext context, string? returnUrl)
    {
        ArgumentNullException.ThrowIfNull(context);

        return Results.Challenge(
            new AuthenticationProperties { RedirectUri = Pages.PageUrls.Local(returnUrl) },
            [AuthSchemes.BffOidc]);
    }

    private static async Task<IResult> UserAsync(
        HttpContext context,
        [FromServices] IAntiforgery antiforgery,
        [FromServices] ITenantAccessResolver access)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(antiforgery);
        ArgumentNullException.ThrowIfNull(access);

        var authentication = await context.AuthenticateAsync(AuthSchemes.Bff);
        if (!authentication.Succeeded || authentication.Principal is not { } principal)
        {
            return Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Not signed in");
        }

        // The double-submit token: the cookie is readable by the SPA, the header value comes from here.
        if (antiforgery.GetAndStoreTokens(context).RequestToken is { } requestToken)
        {
            context.Response.Cookies.Append(BffAuthentication.AntiforgeryCookie, requestToken, new CookieOptions
            {
                HttpOnly = false,
                Secure = true,
                SameSite = SameSiteMode.Strict,
                Path = "/",
                IsEssential = true,
            });
        }

        var subject = principal.FindFirst(ErpClaims.Subject)?.Value;
        var company = Guid.TryParse(principal.FindFirst(ErpClaims.TenantId)?.Value, out var tenant) ? tenant : (Guid?)null;

        var granted = await AccessAsync(access, subject, company, context.RequestAborted);

        return Results.Ok(new
        {
            userId = subject,
            email = principal.FindFirst("email")?.Value ?? principal.Identity?.Name,
            tenantId = company,
            permissions = granted.IsActive ? granted.Permissions.Order(StringComparer.Ordinal).ToArray() : [],
            restrictLocations = granted.IsActive && granted.Scope.IsRestricted,
            warehouseIds = granted.IsActive ? granted.Scope.WarehouseIds.Order().ToArray() : [],
        });
    }

    /// <summary>
    /// What the member may do in the session's company and where, read the way the permission policies read it. It only lets the app
    /// hide a control: every route checks its own permission and scope.
    /// </summary>
    private static async ValueTask<TenantAccess> AccessAsync(
        ITenantAccessResolver access,
        string? subject,
        Guid? company,
        CancellationToken cancellationToken) =>
        Guid.TryParse(subject, out var userId) && company is { } tenantId
            ? await access.GetAsync(userId, new TenantId(tenantId), cancellationToken)
            : TenantAccess.None;

    /// <summary>
    /// Switches the session to another company of the same user: the refresh token buys a new pair of tokens for that company, and
    /// the cookie is re-issued with them. The token server decides whether the membership is active.
    /// </summary>
    private static async Task<IResult> SwitchTenantAsync(
        HttpContext context,
        [FromServices] BffTokenRefresher refresher)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(refresher);

        if (await ReadTenantAsync(context) is not { } tenantId)
        {
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "The body must name a company", extensions: new Dictionary<string, object?> { ["code"] = "bff.invalid_tenant" });
        }

        var authentication = await context.AuthenticateAsync(AuthSchemes.Bff);
        var properties = authentication.Properties;
        if (!authentication.Succeeded || properties?.GetTokenValue("refresh_token") is not { Length: > 0 } refreshToken)
        {
            return Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Not signed in");
        }

        var refreshed = await refresher.RefreshAsync(refreshToken, tenantId, context.RequestAborted);
        if (refreshed.IsFailure)
        {
            // The token server refuses a company the user is not an active member of; the session keeps its current company.
            return refreshed.Error!.Code == "invalid_grant"
                ? Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Company access denied",
                    detail: refreshed.Error.Message,
                    extensions: new Dictionary<string, object?> { ["code"] = "tenancy.membership_inactive" })
                : Results.Problem(statusCode: StatusCodes.Status502BadGateway, title: "The token server did not refresh the session", detail: refreshed.Error.Message);
        }

        BffTokenRefresher.StoreTokens(properties, refreshed.Value);

        // The new session replaces this one only if this one is still there: a password reset may have ended it since the request began.
        context.Items[AuthSchemes.BffReplacedSessionItem] = context.Items[AuthSchemes.BffSessionKeyItem];
        try
        {
            await NewSessionAsync(context, refreshed.Value.Principal, properties);
        }
        catch (SessionEndedException)
        {
            // The browser keeps its cookie as it is: a second switch in the same browser may have just given it a new one.
            context.Response.Headers.Remove(Microsoft.Net.Http.Headers.HeaderNames.SetCookie);
            return Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "The session changed while the company was being switched",
                detail: "The session changed while the company was being switched. Reload the page and try again.",
                extensions: new Dictionary<string, object?> { ["code"] = "bff.session_changed" });
        }

        return Results.NoContent();
    }

    /// <summary>
    /// A new company is a new session (GH #6): the old session id ends here and the cookie names a fresh one. The request's own cookie
    /// handler already holds the old id and would only renew it, so the old session is signed out through it (which also stops its
    /// end-of-request renewal) and the new one is signed in through a fresh handler, which finds no stored session behind the request
    /// cookie any more and therefore stores a new one. A sign-in uses the same path (T78-05), so a second login in one browser never
    /// keeps the session id of the cookie that browser already held. During a company switch the store does not end the old row at
    /// the sign-out but together with writing the new one, and writes none if the old one is already gone (GH #1732).
    /// </summary>
    internal static async Task NewSessionAsync(HttpContext context, System.Security.Claims.ClaimsPrincipal principal, AuthenticationProperties properties)
    {
        await context.SignOutAsync(AuthSchemes.Bff);

        var schemes = context.RequestServices.GetRequiredService<IAuthenticationSchemeProvider>();
        if (await new AuthenticationHandlerProvider(schemes).GetHandlerAsync(context, AuthSchemes.Bff) is not IAuthenticationSignInHandler handler)
        {
            throw new InvalidOperationException($"The {AuthSchemes.Bff} scheme has no sign-in handler.");
        }

        await handler.SignInAsync(principal, properties);
    }

    private static async Task<Guid?> ReadTenantAsync(HttpContext context)
    {
        try
        {
            using var body = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted);
            return body.RootElement.TryGetProperty("tenantId", out var value) && value.TryGetGuid(out var tenantId) ? tenantId : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Ends the session: the refresh token is revoked at the token server first, so a stolen copy dies with the logout, then the
    /// host's cookie and the token server's own session are cleared.
    /// </summary>
    private static async Task<IResult> LogoutAsync(
        HttpContext context,
        [FromServices] BffTokenRefresher refresher,
        [FromServices] IAuditTrail audit,
        [FromServices] ILoggerFactory loggers)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(refresher);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(loggers);

        var authentication = await context.AuthenticateAsync(AuthSchemes.Bff);
        if (authentication.Properties?.GetTokenValue("refresh_token") is { Length: > 0 } refreshToken)
        {
            await refresher.RevokeAsync(refreshToken, context.RequestAborted);
        }

        await RecordLogoutAsync(context, authentication.Principal, audit, loggers);

        return Results.SignOut(new AuthenticationProperties { RedirectUri = "/" }, [AuthSchemes.Bff, AuthSchemes.BffOidc]);
    }

    /// <summary>
    /// Ends the app session of this browser when it belongs to another account than the one that is signing in (ERPCO-931). The
    /// stored session goes, and the refresh token it held is revoked, as at sign-out.
    /// </summary>
    internal static async Task EndSessionOfAnotherAccountAsync(HttpContext context, System.Security.Claims.ClaimsPrincipal signingIn)
    {
        var authentication = await context.AuthenticateAsync(AuthSchemes.Bff);
        if (authentication.Principal is not { } current)
        {
            return;
        }

        var claim = context.RequestServices.GetRequiredService<IOptions<IdentityOptions>>().Value.ClaimsIdentity.UserIdClaimType;
        if (Guid.TryParse(current.FindFirst(ErpClaims.Subject)?.Value, out var held)
            && Guid.TryParse(signingIn.FindFirst(claim)?.Value, out var next)
            && held == next)
        {
            return;
        }

        if (authentication.Properties?.GetTokenValue("refresh_token") is { Length: > 0 } refreshToken)
        {
            await context.RequestServices.GetRequiredService<BffTokenRefresher>().RevokeAsync(refreshToken, context.RequestAborted);
        }

        await RecordLogoutAsync(
            context,
            current,
            context.RequestServices.GetRequiredService<IAuditTrail>(),
            context.RequestServices.GetRequiredService<ILoggerFactory>());
        await context.SignOutAsync(AuthSchemes.Bff);
    }

    /// <summary>
    /// The trail row of the session that ends: the company the cookie names and the user it belongs to. Unlike every other security
    /// event, a failed write does not fail the logout: a session that cannot end is the worse outcome, so the failure is logged and
    /// the sign-out goes ahead (fail-open).
    /// </summary>
    private static async Task RecordLogoutAsync(
        HttpContext context, System.Security.Claims.ClaimsPrincipal? principal, IAuditTrail audit, ILoggerFactory loggers)
    {
        var actor = Guid.TryParse(principal?.FindFirst(ErpClaims.Subject)?.Value, out var userId) ? userId : (Guid?)null;
        var company = Guid.TryParse(principal?.FindFirst(ErpClaims.TenantId)?.Value, out var tenant) ? new TenantId(tenant) : (TenantId?)null;
        try
        {
            await audit.RecordAsync("identity.session", "logout", AuditChanges.Serialize(AuditNetwork.Fields(context)), actor, company, context.RequestAborted);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            loggers.CreateLogger("ErpCore.Api.Bff.Logout").LogoutAuditFailed(exception, actor);
        }
    }
}
