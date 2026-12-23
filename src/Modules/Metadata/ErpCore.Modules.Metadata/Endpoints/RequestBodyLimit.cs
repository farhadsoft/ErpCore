using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Metadata.Endpoints;

/// <summary>
/// Caps the request body of the endpoints that take a whole document. MVC's <c>RequestSizeLimitAttribute</c> is a filter and never
/// runs for a minimal API, and an endpoint filter runs after the body is bound, when a chunked body has been read already. So the cap
/// wraps the whole route: it refuses a declared size up front and gives the server the cap before the first byte is read, and a body
/// that declares no size and grows past it gets the same answer.
/// </summary>
internal static class RequestBodyLimit
{
    public static RouteHandlerBuilder LimitBody(this RouteHandlerBuilder builder, long bytes)
    {
        builder.Add(endpoint =>
        {
            var route = endpoint.RequestDelegate
                ?? throw new InvalidOperationException("A body limit needs a route to limit.");
            endpoint.RequestDelegate = http => RunAsync(http, route, bytes);
        });
        return builder;
    }

    /// <summary>The one answer to a body over the cap, however the server found out.</summary>
    public static IResult Refused(long bytes) => MetadataProblems.Failure(new Error(
        "metadata.limit_exceeded",
        $"The request body may be at most {bytes} bytes."));

    private static async Task RunAsync(HttpContext http, RequestDelegate route, long bytes)
    {
        if (http.Request.ContentLength > bytes)
        {
            await Refused(bytes).ExecuteAsync(http);
            return;
        }

        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } feature)
        {
            feature.MaxRequestBodySize = bytes;
        }

        try
        {
            await route(http);
        }
        catch (BadHttpRequestException exception) when (TooLarge(exception.StatusCode, http))
        {
            await Refused(bytes).ExecuteAsync(http);
            return;
        }

        // Body binding does not throw: it leaves an empty 413 behind.
        if (TooLarge(http.Response.StatusCode, http) && http.Response.ContentType is null)
        {
            await Refused(bytes).ExecuteAsync(http);
        }
    }

    private static bool TooLarge(int status, HttpContext http) =>
        status == StatusCodes.Status413PayloadTooLarge && !http.Response.HasStarted;
}
