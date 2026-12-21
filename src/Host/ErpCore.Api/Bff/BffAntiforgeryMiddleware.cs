using ErpCore.Infrastructure.Authorization;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;

namespace ErpCore.Api.Bff;

/// <summary>
/// A state-changing request that rides on the session cookie must carry the antiforgery token, or a page on another site could
/// act as the user. Requests the session reads as bearer requests are exempt: the browser does not send those by itself, and the SPA
/// (or a script it runs) sets the header on purpose. Any other <c>Authorization</c> header leaves the request on the cookie. The
/// exemption is for <c>/api</c> only: the <c>/bff</c> endpoints always use the cookie, so they always need the token.
/// </summary>
internal sealed class BffAntiforgeryMiddleware(RequestDelegate next, IAntiforgery antiforgery)
{
    private static readonly string[] ProtectedPrefixes = ["/api", "/bff"];

    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (NeedsValidation(context))
        {
            try
            {
                await antiforgery.ValidateRequestAsync(context);
            }
            catch (AntiforgeryValidationException)
            {
                await Results.Problem(
                        statusCode: StatusCodes.Status400BadRequest,
                        title: "The antiforgery token is missing or invalid",
                        detail: "Fetch /bff/user for a token and send it in the X-XSRF-TOKEN header.",
                        extensions: new Dictionary<string, object?> { ["code"] = "bff.antiforgery" })
                    .ExecuteAsync(context);
                return;
            }
        }

        await next(context);
    }

    private static bool NeedsValidation(HttpContext context)
    {
        if (HttpMethods.IsGet(context.Request.Method)
            || HttpMethods.IsHead(context.Request.Method)
            || HttpMethods.IsOptions(context.Request.Method)
            || HttpMethods.IsTrace(context.Request.Method))
        {
            return false;
        }

        var path = context.Request.Path;
        if (!ProtectedPrefixes.Any(prefix => path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        // The /bff endpoints always use the session cookie, so they always need the token.
        return path.StartsWithSegments("/bff", StringComparison.OrdinalIgnoreCase) || !BffAuthentication.CarriesBearer(context.Request);
    }
}
