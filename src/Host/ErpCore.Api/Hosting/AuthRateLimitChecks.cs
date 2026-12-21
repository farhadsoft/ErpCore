using ErpCore.Infrastructure.RateLimiting;
using Microsoft.AspNetCore.Http;

namespace ErpCore.Api.Hosting;

/// <summary>
/// The per-address limit is the <c>auth-strict</c> policy on the page; this adds the per-address-of-the-account limit, so one
/// account cannot be attacked from many addresses, and the one answer every limited page shows.
/// </summary>
internal sealed class AuthRateLimitChecks(AuthRateLimits limits)
{
    public const string TooMany = "Too many attempts. Try again later.";

    /// <summary>The longest email address the account pages take; RFC 5321 allows 254.</summary>
    public const int MaxEmailLength = 256;

    /// <summary>
    /// Whether <paramref name="email"/> may reach the limiters and the account lookup: not longer than <see cref="MaxEmailLength"/>,
    /// so no oversized key is kept; free of control characters, which no address holds, and valid
    /// Unicode text, so the lookup and the database only see text they accept.
    /// </summary>
    public static bool IsEmailInput(string? email)
    {
        if (string.IsNullOrWhiteSpace(email) || email.Length > MaxEmailLength || email.Any(char.IsControl))
        {
            return false;
        }

        try
        {
            _ = email.Normalize();
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Counts one attempt against the normalised email address.</summary>
    public bool AllowsEmail(string email) =>
        AuthRateLimits.TryAcquire(limits.StrictEmailLimiter, AuthRateLimits.EmailKey(email));

    /// <summary>
    /// Counts one sign-in attempt against the email address and the client address together: a stranger who uses up the
    /// limit for an account blocks only their own address, not the account's owner. Guessing from many addresses is bounded by
    /// the failure limits in the sign-in itself.
    /// </summary>
    public bool AllowsSignIn(string email, HttpContext context) =>
        AuthRateLimits.TryAcquire(limits.StrictEmailLimiter, AuthRateLimits.SignInKey(email, AuthRateLimits.ClientIp(context)));

    /// <summary>The status a limited page answers with; the body is the page's own message.</summary>
    public static void MarkLimited(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.StatusCode = StatusCodes.Status429TooManyRequests;
    }
}
