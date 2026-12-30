using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace ErpCore.Api.Bff;

/// <summary>
/// Keeps the browser session alive without the browser: when the access token is about to expire, the host redeems the refresh
/// token on its backchannel, validates the new identity token and re-issues its own cookie. A refused refresh ends the session,
/// which is how a disabled membership takes effect at the next refresh. A password reset revokes the user's refresh tokens and
/// changes the security stamp the token server checks on every refresh, so it ends the session at the next refresh too: within the
/// access token's lifetime (15 minutes), which the session keeps until then.
/// </summary>
internal sealed partial class BffTokenRefresher(
    IOptionsMonitor<OpenIdConnectOptions> oidcOptions,
    IClock clock,
    ILogger<BffTokenRefresher> logger)
{
    /// <summary>Refresh this long before the access token expires, so a request never races the expiry.</summary>
    private static readonly TimeSpan Margin = TimeSpan.FromMinutes(1);

    // ponytail: in-process dedupe, single instance only; a second instance needs a distributed lock, and with zero reuse leeway the
    // same refresh token presented twice would end the session instead of refreshing it.
    private static readonly ConcurrentDictionary<string, Lazy<Task<Result<BffSession>>>> InFlight = new();

    /// <summary>
    /// How long a successful refresh still answers for the token it spent: a request that read the session before the new token was
    /// written may get here after the refresh finished.
    /// </summary>
    private static readonly TimeSpan Kept = TimeSpan.FromSeconds(30);

    private const string RefreshTokenName = "refresh_token";

    private const string TokenPrefix = ".Token.";

    public async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var expiresAt = ParseExpiry(context.Properties.GetTokenValue("expires_at"));
        if (expiresAt - clock.UtcNow > Margin || context.Properties.GetTokenValue(RefreshTokenName) is not { Length: > 0 } refreshToken)
        {
            return;
        }

        var refreshed = await RefreshAsync(refreshToken, tenantId: null, context.HttpContext.RequestAborted);
        if (refreshed.IsFailure)
        {
            LogRefreshRefused(logger, refreshed.Error!.Code);
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(AuthSchemes.Bff);
            return;
        }

        context.ReplacePrincipal(refreshed.Value.Principal);
        StoreTokens(context.Properties, refreshed.Value);
        context.ShouldRenew = true;
        await StoreNowAsync(context);
    }

    /// <summary>
    /// Writes the new token to the session's row now. The cookie handler writes it only when the response starts, so a slow or
    /// abandoned request would leave the spent token stored, and a later request would present it again.
    /// </summary>
    private static Task StoreNowAsync(CookieValidatePrincipalContext context) =>
        context.Options.SessionStore is { } store && context.HttpContext.Items[AuthSchemes.BffSessionKeyItem] is string key
            ? store.RenewAsync(key, new AuthenticationTicket(context.Principal!, context.Properties, context.Scheme.Name))
            : Task.CompletedTask;

    /// <summary>Redeems a session's refresh token, optionally for another company (the tenant switcher).</summary>
    public Task<Result<BffSession>> RefreshAsync(string refreshToken, Guid? tenantId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(refreshToken);

        // One refresh per token and company: requests that arrive while it runs, or shortly after, get its result instead of spending
        // the token again. The company is in the key, so a switch's result never answers a request for another company.
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(refreshToken))) + tenantId;
        var shared = InFlight.GetOrAdd(key, entry => new Lazy<Task<Result<BffSession>>>(() =>
        {
            var refresh = RefreshCoreAsync(refreshToken, tenantId);
            _ = EvictLaterAsync(entry, refresh);
            return refresh;
        }));
        return shared.Value;
    }

    /// <summary>
    /// Revokes a refresh token at the token server, so a copy of it (or the one in a stolen cookie) stops working the moment the
    /// user logs out. Best effort: the local session ends even if the token server cannot be reached, so a failed call is logged
    /// and not thrown (GH #1731).
    /// </summary>
    public async Task RevokeAsync(string refreshToken, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(refreshToken);

        try
        {
            await SendRevocationAsync(refreshToken, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogRevocationUnreachable(logger, exception);
        }
    }

    private async Task SendRevocationAsync(string refreshToken, CancellationToken cancellationToken)
    {
        var options = oidcOptions.Get(AuthSchemes.BffOidc);
        var configuration = await options.ConfigurationManager!.GetConfigurationAsync(cancellationToken);
        if (configuration.RevocationEndpoint is not { } revocationEndpoint)
        {
            LogRevocationSkipped(logger);
            return;
        }

        using var response = await options.Backchannel.PostAsync(
            revocationEndpoint,
            new FormUrlEncodedContent(new Dictionary<string, string?>
            {
                ["token"] = refreshToken,
                ["token_type_hint"] = RefreshTokenName,
                ["client_id"] = options.ClientId,
                ["client_secret"] = options.ClientSecret,
            }),
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            LogRevocationFailed(logger, (int) response.StatusCode);
        }
    }

    /// <summary>Stores the tokens the cookie carries, so the next request can refresh again.</summary>
    public static void StoreTokens(AuthenticationProperties properties, BffSession session)
    {
        ArgumentNullException.ThrowIfNull(properties);
        ArgumentNullException.ThrowIfNull(session);

        SetSessionTokens(properties, session.RefreshToken, session.ExpiresAt);
    }

    /// <summary>
    /// Drops the tokens the session does not need. The OpenID Connect handler saves the access, identity and refresh tokens in the
    /// ticket; only the refresh token and the expiry are read afterwards, and every extra byte is a byte the browser sends back on
    /// each request.
    /// </summary>
    public static void KeepRefreshOnly(AuthenticationProperties properties)
    {
        ArgumentNullException.ThrowIfNull(properties);

        var redundant = properties.Items.Keys
            .Where(key => key.StartsWith(TokenPrefix, StringComparison.Ordinal)
                && key != TokenPrefix + RefreshTokenName
                && key != TokenPrefix + "expires_at")
            .ToList();
        foreach (var key in redundant)
        {
            properties.Items.Remove(key);
        }
    }

    private static void SetSessionTokens(AuthenticationProperties properties, string refreshToken, DateTimeOffset expiresAt) =>
        properties.StoreTokens(
        [
            new AuthenticationToken { Name = RefreshTokenName, Value = refreshToken },
            new AuthenticationToken { Name = "expires_at", Value = expiresAt.ToString("o", CultureInfo.InvariantCulture) },
        ]);

    private async Task<Result<BffSession>> RefreshCoreAsync(string refreshToken, Guid? tenantId)
    {
        var options = oidcOptions.Get(AuthSchemes.BffOidc);
        var configuration = await options.ConfigurationManager!.GetConfigurationAsync(CancellationToken.None);
        if (configuration.TokenEndpoint is not { } tokenEndpoint)
        {
            return Result.Failure<BffSession>(new Error("bff.no_token_endpoint", "The token server does not publish a token endpoint."));
        }

        var form = new Dictionary<string, string?>
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = options.ClientId,
            ["client_secret"] = options.ClientSecret,
            [RefreshTokenName] = refreshToken,
        };
        if (tenantId is { } tenant)
        {
            form["tenant_id"] = tenant.ToString();
        }

        using var response = await options.Backchannel.PostAsync(tokenEndpoint, new FormUrlEncodedContent(form), CancellationToken.None);
        var body = await response.Content.ReadAsStringAsync(CancellationToken.None);
        if (!response.IsSuccessStatusCode)
        {
            var failure = JsonSerializer.Deserialize<RefreshErrorBody>(body);
            return Result.Failure<BffSession>(new Error(
                failure?.Error ?? "bff.refresh_failed",
                failure?.ErrorDescription ?? $"The token server answered {(int) response.StatusCode}."));
        }

        var message = new OpenIdConnectMessage(body);
        if (message.IdToken is not { } idToken
            || message.RefreshToken is not { } rotated
            || !double.TryParse(message.ExpiresIn, NumberStyles.Float, CultureInfo.InvariantCulture, out var expiresIn))
        {
            return Result.Failure<BffSession>(new Error("bff.refresh_incomplete", "The token server's refresh response is incomplete."));
        }

        var principal = await PrincipalAsync(options, idToken, configuration);
        if (principal is null)
        {
            return Result.Failure<BffSession>(new Error("bff.invalid_id_token", "The identity token of the refresh response is not valid."));
        }

        return Result.Success(new BffSession(rotated, clock.UtcNow.AddSeconds(expiresIn), principal));
    }

    /// <summary>
    /// Validates the identity token against the issuer's published keys. The handler's own parameters are reused, with the
    /// configuration resolved once and the issuer and keys taken from it, so no second discovery round trip is needed.
    /// </summary>
    private static async Task<ClaimsPrincipal?> PrincipalAsync(
        OpenIdConnectOptions options,
        string idToken,
        OpenIdConnectConfiguration configuration)
    {
        var parameters = options.TokenValidationParameters.Clone();
        parameters.ValidIssuer ??= configuration.Issuer;
        parameters.IssuerSigningKeys = configuration.SigningKeys;

        var validated = await options.TokenHandler.ValidateTokenAsync(idToken, parameters);
        return validated.IsValid ? new ClaimsPrincipal(validated.ClaimsIdentity) : null;
    }

    private static DateTimeOffset? ParseExpiry(string? value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var expiresAt) ? expiresAt : null;

    /// <summary>A successful refresh is forgotten after <see cref="Kept"/>; a refused or failed one at once, so the next request asks again.</summary>
    private static async Task EvictLaterAsync(string key, Task<Result<BffSession>> refresh)
    {
        await ((Task) refresh).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (refresh is { IsCompletedSuccessfully: true, Result.IsSuccess: true })
        {
            await Task.Delay(Kept);
        }

        _ = InFlight.TryRemove(key, out _);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The token server does not publish a revocation endpoint; the session's refresh token stays valid")]
    private static partial void LogRevocationSkipped(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Revoking the session's refresh token failed with {StatusCode}")]
    private static partial void LogRevocationFailed(ILogger logger, int statusCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The revocation of the session's refresh token did not reach the token server; the session ends here all the same")]
    private static partial void LogRevocationUnreachable(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Cookie refresh refused ({Code})")]
    private static partial void LogRefreshRefused(ILogger logger, string code);

    private sealed record RefreshErrorBody(
        [property: JsonPropertyName("error")] string? Error,
        [property: JsonPropertyName("error_description")] string? ErrorDescription);
}
