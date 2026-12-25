using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ErpCore.Infrastructure.Idempotency;

/// <summary>
/// Wraps one route in an <c>Idempotency-Key</c>: without the header the route behaves exactly as before; with it, the first request
/// runs and its status and body are remembered for 24 hours, and a repeat of the key replays that response with
/// <c>Idempotent-Replay: true</c> instead of running the command again. A repeat while the first still runs is a 409
/// <c>idempotency.in_progress</c>. An answer is its user's: another user's repeat of the key is a 409 <c>idempotency.key_used</c>
/// that carries nothing of the answer, and the command does not run.
///
/// The filter holds the key for the whole command (<see cref="IIdempotencyStore.HoldAsync"/>) and arms the recorder, and the command
/// writes its own answer into its transaction (<see cref="IIdempotencyRecorder"/>). A request that lost the key's unique index to a
/// concurrent one rolled back with it and replays the winner. A refusal (4xx) is rendered and stored before the client sees it, so a
/// refusal that loses to a concurrent success answers with that success. A failure (5xx or an exception) stores nothing: the command
/// rolled back, or it committed together with its answer, which the retry then replays.
/// </summary>
internal sealed class IdempotencyFilter(string module, Type viewType, Func<object?, IResult> answer) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);

        var http = context.HttpContext;
        var request = http.Request;
        if (!request.Headers.TryGetValue(IdempotencyErrors.Header, out var values) || values.ToString() is not { Length: > 0 } text)
        {
            return await next(context);
        }

        var key = text.Trim();
        if (key.Length > 200)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "An Idempotency-Key is at most 200 characters.",
                extensions: new Dictionary<string, object?> { ["code"] = IdempotencyErrors.InvalidKey });
        }

        var services = http.RequestServices;
        var store = services.GetRequiredKeyedService<IIdempotencyStore>(module);
        await using var hold = await store.HoldAsync(key, $"{request.Method} {request.Path}", http.RequestAborted);
        switch (hold.Outcome)
        {
            case IdempotencyOutcome.Unkeyed:
                return await next(context);
            case IdempotencyOutcome.Replay:
                return Replay(http, hold.Answer!);
            case IdempotencyOutcome.InProgress:
                return InProgress();
        }

        var recorder = services.GetRequiredService<IdempotencyRecorder>();
        recorder.Arm(http, hold, store.Context, viewType, answer);

        object? result;
        try
        {
            result = await next(context);
        }
        catch (Exception exception) when (store.IsKeyConflict(exception))
        {
            // Two requests found the key free; the other one committed first, so this command rolled back with its key row.
            return await store.WinnerAsync(hold) is { } winner ? Replay(http, winner) : InProgress();
        }

        var endpointResult = result as IResult
            ?? throw new InvalidOperationException($"{hold.Endpoint} is idempotent, so it answers with an IResult.");
        if (recorder.Recorded && endpointResult is IStatusCodeHttpResult { StatusCode: < StatusCodes.Status400BadRequest })
        {
            return endpointResult;
        }

        var rendered = await RenderedResult.RenderAsync(http, endpointResult);
        if (rendered.StatusCode >= StatusCodes.Status500InternalServerError)
        {
            return rendered;
        }

        if (rendered.StatusCode < StatusCodes.Status400BadRequest)
        {
            // A wiring fault: the route's command never recorded its answer. Storing it now is outside the command's transaction, but a
            // retry that finds no row would run the command again. The crash and coverage tests fail on such a route.
            IdempotencyLog.Unrecorded(services.GetRequiredService<ILogger<IdempotencyFilter>>(), hold.Endpoint, rendered.StatusCode);
        }

        if (await store.RememberAsync(hold, rendered.StatusCode, rendered.Text))
        {
            return rendered;
        }

        return await store.WinnerAsync(hold) is { } committed ? Replay(http, committed) : InProgress();
    }

    private static IResult Replay(HttpContext http, IdempotencyAnswer answer)
    {
        if (ReferenceEquals(answer, IdempotencyAnswer.Foreign))
        {
            return KeyUsed();
        }

        http.Response.Headers["Idempotent-Replay"] = "true";
        return Results.Content(
            answer.Body,
            answer.Status >= StatusCodes.Status400BadRequest ? "application/problem+json" : "application/json",
            statusCode: answer.Status);
    }

    private static IResult KeyUsed() =>
        Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "This Idempotency-Key was already used by another user.",
            extensions: new Dictionary<string, object?> { ["code"] = IdempotencyErrors.KeyUsed });

    private static IResult InProgress() =>
        Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "The same command is still running; retry once it has answered.",
            extensions: new Dictionary<string, object?> { ["code"] = IdempotencyErrors.InProgress });
}

/// <summary>
/// An endpoint's answer rendered once into memory: the status, headers and bytes the client receives, and the text the key row
/// stores. Rendering on a scratch context of the same request (its services, trace id, path and headers) gives the bytes the route
/// itself would have written.
/// </summary>
internal sealed class RenderedResult : IResult
{
    private readonly IHeaderDictionary _headers;

    private readonly byte[] _body;

    private RenderedResult(int statusCode, IHeaderDictionary headers, byte[] body)
    {
        StatusCode = statusCode;
        _headers = headers;
        _body = body;
    }

    public int StatusCode { get; }

    public string Text => Encoding.UTF8.GetString(_body);

    public static async Task<RenderedResult> RenderAsync(HttpContext http, IResult result)
    {
        var scratch = new DefaultHttpContext
        {
            RequestServices = http.RequestServices,
            TraceIdentifier = http.TraceIdentifier,
            User = http.User,
        };
        var request = scratch.Request;
        request.Method = http.Request.Method;
        request.Scheme = http.Request.Scheme;
        request.Host = http.Request.Host;
        request.PathBase = http.Request.PathBase;
        request.Path = http.Request.Path;
        request.QueryString = http.Request.QueryString;
        foreach (var (name, value) in http.Request.Headers)
        {
            request.Headers[name] = value;
        }

        using var body = new MemoryStream();
        scratch.Response.Body = body;
        await result.ExecuteAsync(scratch);
        await scratch.Response.CompleteAsync();
        return new RenderedResult(scratch.Response.StatusCode, scratch.Response.Headers, body.ToArray());
    }

    public async Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        var response = httpContext.Response;
        response.StatusCode = StatusCode;
        foreach (var (name, value) in _headers)
        {
            response.Headers[name] = value;
        }

        await response.Body.WriteAsync(_body, httpContext.RequestAborted);
    }
}
