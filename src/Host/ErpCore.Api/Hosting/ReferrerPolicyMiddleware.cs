using Microsoft.AspNetCore.Http;

namespace ErpCore.Api.Hosting;

/// <summary>
/// Every response carries <c>Referrer-Policy: no-referrer</c>, so a token in the query string of an account link (invitation, password
/// reset, email confirmation) never leaves the page in a <c>Referer</c> header. Registered first, it also covers the answers made before
/// a page runs: the antiforgery 400 and the rate-limit 429. The header is set when the response starts rather than on the way in,
/// because the exception handler clears the headers before it writes its 500.
/// </summary>
internal sealed class ReferrerPolicyMiddleware(RequestDelegate next)
{
    public const string HeaderName = "Referrer-Policy";

    public const string NoReferrer = "no-referrer";

    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Response.OnStarting(static state =>
        {
            ((HttpResponse)state).Headers[HeaderName] = NoReferrer;
            return Task.CompletedTask;
        }, context.Response);

        return next(context);
    }
}
