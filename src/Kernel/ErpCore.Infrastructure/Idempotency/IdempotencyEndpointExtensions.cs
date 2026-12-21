using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace ErpCore.Infrastructure.Idempotency;

/// <summary>How a module makes one of its routes accept an <c>Idempotency-Key</c>.</summary>
public static class IdempotencyEndpointExtensions
{
    /// <summary>
    /// Adds the idempotency filter of <paramref name="module"/>'s key table. <paramref name="answer"/> is the route's own success
    /// answer for the view its command returns: the command renders it into its key row through <see cref="IIdempotencyRecorder"/>,
    /// so the route must answer success with exactly this function.
    /// </summary>
    public static RouteHandlerBuilder Idempotent<TView>(this RouteHandlerBuilder builder, string module, Func<TView, IResult> answer)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(answer);

        return builder
            .AddEndpointFilter(new IdempotencyFilter(module, typeof(TView), view => answer((TView) view!)))
            .WithMetadata(new IdempotentEndpointMetadata(module));
    }
}

/// <summary>Marks a route that accepts an <c>Idempotency-Key</c>, so a test can list every one of them.</summary>
internal sealed record IdempotentEndpointMetadata(string Module);
