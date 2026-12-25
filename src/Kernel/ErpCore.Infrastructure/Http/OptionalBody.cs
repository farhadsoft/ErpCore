using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Metadata;

namespace ErpCore.Infrastructure.Http;

/// <summary>A route whose JSON body may be left out altogether.</summary>
public static class OptionalBody
{
    /// <summary>
    /// Lets a request with no body and no content type reach the route. A route with an optional <c>[FromBody]</c> parameter says it takes
    /// JSON, so routing hands a request without a content type to the <c>/api</c> fallback, which takes anything, and the caller gets
    /// 404. Without that metadata routing no longer chooses by content type; the binding still refuses a body that is not JSON.
    /// </summary>
    public static TBuilder BodyMayBeMissing<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Finally(endpoint =>
        {
            for (var index = endpoint.Metadata.Count - 1; index >= 0; index--)
            {
                if (endpoint.Metadata[index] is IAcceptsMetadata)
                {
                    endpoint.Metadata.RemoveAt(index);
                }
            }
        });
        return builder;
    }
}
