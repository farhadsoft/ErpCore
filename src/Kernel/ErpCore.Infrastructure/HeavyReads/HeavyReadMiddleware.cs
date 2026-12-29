using ErpCore.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;

namespace ErpCore.Infrastructure.HeavyReads;

/// <summary>
/// Gives each route marked <c>HeavyRead()</c> its turn at the <see cref="HeavyReadGate"/>. It runs after authorization, so a
/// refused caller never waits. The answer is written to a buffer (memory, then a temporary file) and sent after the turn is
/// given back, so a slow browser holds up nobody. A read that alone does not fit in memory is refused, not a failed process.
/// </summary>
public sealed partial class HeavyReadMiddleware(RequestDelegate next, ILogger<HeavyReadMiddleware> logger)
{
    public const string Busy = "app.report_busy";
    public const string TooLarge = "app.report_too_large";

    private const int MemoryThreshold = 1024 * 1024;
    private const string RetryAfterSeconds = "10";

    public async Task InvokeAsync(HttpContext context, HeavyReadGate gate, ITenantContext tenant)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(tenant);

        if (context.GetEndpoint()?.Metadata.GetMetadata<HeavyReadMetadata>() is not { } read || read.IsSmall(context.Request))
        {
            await next(context);
            return;
        }

        var turn = await gate.TryEnterAsync(tenant.Current, context.RequestAborted);
        if (turn is null)
        {
            await RefusedAsBusy(context).ExecuteAsync(context);
            return;
        }

        // Whatever fails from here on, the turn is given back; giving it back twice does nothing.
        using var held = turn;
        await using var answer = new FileBufferingWriteStream(MemoryThreshold);
        if (!await RunAsync(context, turn, answer))
        {
            context.Response.Headers.Remove(HeaderNames.ContentDisposition);
            context.Response.ContentLength = null;
            context.Response.ContentType = null;
            await TooLargeAnswer().ExecuteAsync(context);
            return;
        }

        await answer.DrainBufferAsync(context.Response.Body, context.RequestAborted);
    }

    /// <summary>Runs the route into the buffer and gives the turn back; false when it ran out of memory.</summary>
    private async Task<bool> RunAsync(HttpContext context, IDisposable turn, Stream answer)
    {
        using (turn)
        {
            var real = context.Features.GetRequiredFeature<IHttpResponseBodyFeature>();
            // Without the real feature behind it, so that nothing is started or sent while the route runs.
            var buffered = new StreamResponseBodyFeature(answer);
            context.Features.Set<IHttpResponseBodyFeature>(buffered);
            try
            {
                await next(context);
                await buffered.CompleteAsync();
                return true;
            }
            catch (Exception exception) when (OutOfMemory(exception) && !context.Response.HasStarted)
            {
                DidNotFit(logger, exception, context.Request.Path);
                return false;
            }
            finally
            {
                context.Features.Set(real);
            }
        }
    }

    /// <summary>The database driver and the serializer may wrap the runtime's exception in their own.</summary>
    public static bool OutOfMemory(Exception? exception) => exception switch
    {
        null => false,
        OutOfMemoryException => true,
        AggregateException many => many.InnerExceptions.Any(OutOfMemory),
        _ => OutOfMemory(exception.InnerException),
    };

    /// <summary>No place in the line; also the answer of a route with a line of its own.</summary>
    public static IResult RefusedAsBusy(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Response.Headers.RetryAfter = RetryAfterSeconds;
        return Refusal(Busy, "Another large report is running. Try again in a moment.");
    }

    /// <summary>The answer of a route outside the line whose read did not fit in memory; it is logged as here.</summary>
    public static IResult RefusedAsTooLarge(HttpContext context, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(context);
        DidNotFit(context.RequestServices.GetRequiredService<ILogger<HeavyReadMiddleware>>(), exception, context.Request.Path);
        return TooLargeAnswer();
    }

    private static IResult TooLargeAnswer() =>
        Refusal(TooLarge, "This is too much data for one report. Choose a shorter period or add a filter.");

    /// <summary>Written as a problem whatever the request's <c>Accept</c> says: a download may ask for CSV only.</summary>
    private static IResult Refusal(string code, string title) =>
        Results.Problem(
            title: title,
            statusCode: StatusCodes.Status503ServiceUnavailable,
            extensions: new Dictionary<string, object?> { ["code"] = code });

    [LoggerMessage(Level = LogLevel.Warning, Message = "A read of {Path} did not fit in memory and was refused.")]
    private static partial void DidNotFit(ILogger logger, Exception exception, PathString path);
}
