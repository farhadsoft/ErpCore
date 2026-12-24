using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Infrastructure.Http;

/// <summary>
/// Caps the request body of the endpoints that take a whole document. MVC's <c>RequestSizeLimitAttribute</c> is a filter and never
/// runs for a minimal API, and an endpoint filter runs after the body is bound, when a chunked body has been read already. So the cap
/// wraps the whole route: it refuses a declared size up front and gives the server the cap before the first byte is read, and a body
/// that declares no size and grows past it gets the same answer.
/// </summary>
public static class RequestBodyLimit
{
    /// <summary>Caps the route's body at <paramref name="bytes"/>; <paramref name="problem"/> is the module's own mapping of an error to an answer.</summary>
    public static RouteHandlerBuilder LimitBody(this RouteHandlerBuilder builder, long bytes, Func<Error, IResult> problem)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(problem);
        builder.Add(endpoint =>
        {
            var route = endpoint.RequestDelegate
                ?? throw new InvalidOperationException("A body limit needs a route to limit.");
            endpoint.RequestDelegate = http => RunAsync(http, route, bytes, problem);
        });
        return builder;
    }

    /// <summary>The one answer to a body over the cap, however the server found out.</summary>
    public static Error Refused(long bytes) => new(
        "metadata.limit_exceeded",
        $"The request body may be at most {bytes} bytes.");

    private static async Task RunAsync(HttpContext http, RequestDelegate route, long bytes, Func<Error, IResult> problem)
    {
        if (http.Request.ContentLength > bytes)
        {
            await problem(Refused(bytes)).ExecuteAsync(http);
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
            await problem(Refused(bytes)).ExecuteAsync(http);
            return;
        }

        // Body binding does not throw: it leaves an empty 413 behind.
        if (TooLarge(http.Response.StatusCode, http) && http.Response.ContentType is null)
        {
            await problem(Refused(bytes)).ExecuteAsync(http);
        }
    }

    private static bool TooLarge(int status, HttpContext http) =>
        status == StatusCodes.Status413PayloadTooLarge && !http.Response.HasStarted;
}
