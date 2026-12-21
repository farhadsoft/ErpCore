using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Metadata.Endpoints;

/// <summary>
/// Caps the request body of the endpoints that take a whole document. MVC's <c>RequestSizeLimitAttribute</c> is a filter and never
/// runs for a minimal API, so the check is an endpoint filter: it refuses a declared size up front and tells Kestrel the same cap,
/// which also stops a chunked body that declares none.
/// </summary>
internal static class RequestBodyLimit
{
    public static RouteHandlerBuilder LimitBody(this RouteHandlerBuilder builder, long bytes) =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            if (http.Request.ContentLength > bytes)
            {
                return MetadataProblems.Failure(new Error(
                    "metadata.limit_exceeded",
                    $"The request body may be at most {bytes} bytes."));
            }

            var feature = http.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (feature is { IsReadOnly: false })
            {
                feature.MaxRequestBodySize = bytes;
            }

            return await next(context);
        });
}
