using System.Diagnostics;
using ErpCore.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ErpCore.Infrastructure.Logging;

/// <summary>
/// Writes one line per request (method, route template, status, milliseconds, and the exception's type when it failed) and opens the
/// log scope every other line of the request carries: company, user and route template. The outermost middleware, so the line is
/// written for a 500 from the exception handler and for a 429 from the rate limiter too. <c>/health</c> and <c>/alive</c> are skipped:
/// a monitor polls them every few seconds.
/// </summary>
public sealed class RequestLoggingMiddleware(RequestDelegate next, ILoggerFactory loggerFactory)
{
    /// <summary>What an unknown method logs instead of the method itself: Kestrel accepts any token, so the method is text a client chose.</summary>
    public const string OtherMethod = "OTHER";

    /// <summary>What a request that matched no endpoint logs instead of its path.</summary>
    public const string Unmatched = "unmatched";

    private static readonly EventId RequestEvent = new(1, "Request");

    private static readonly HashSet<string> KnownMethods = new(StringComparer.Ordinal)
    {
        HttpMethods.Get, HttpMethods.Post, HttpMethods.Put, HttpMethods.Patch, HttpMethods.Delete, HttpMethods.Head,
        HttpMethods.Options, HttpMethods.Trace, HttpMethods.Connect,
    };

    private readonly ILogger _logger = loggerFactory.CreateLogger(ErpLogFields.RequestCategory);

    public async Task InvokeAsync(HttpContext context)
    {
        if (IsProbe(context.Request.Path))
        {
            await next(context);
            return;
        }

        // Routing has already run (the host puts UseRouting in front of the pipeline), so the endpoint is known here. It is read now
        // because the exception handler clears it before it writes its 500.
        var route = RouteTemplate(context.GetEndpoint());
        using var scope = ErpLogContext.Push(ErpLogScope.ForRequest(context.RequestServices.GetService<TenantContext>(), route));
        var started = Stopwatch.GetTimestamp();
        Exception? thrown = null;
        try
        {
            await next(context);
        }
        catch (Exception exception)
        {
            thrown = exception;
            throw;
        }
        finally
        {
            var status = thrown is null || context.Response.HasStarted ? context.Response.StatusCode : StatusCodes.Status500InternalServerError;
            var failure = thrown ?? context.Features.Get<IExceptionHandlerFeature>()?.Error;
            var entry = new RequestLogEntry(
                KnownMethods.Contains(context.Request.Method) ? context.Request.Method : OtherMethod,
                route,
                status,
                Math.Round(Stopwatch.GetElapsedTime(started).TotalMilliseconds, 1),
                failure?.GetType().FullName);
            _logger.Log(LogLevel.Information, RequestEvent, entry, null, static (state, _) => state.ToString());
        }
    }

    private static bool IsProbe(PathString path) =>
        path.Equals("/health", StringComparison.OrdinalIgnoreCase) || path.Equals("/alive", StringComparison.OrdinalIgnoreCase);

    private static string RouteTemplate(Endpoint? endpoint) =>
        endpoint is RouteEndpoint { RoutePattern.RawText: { Length: > 0 } template }
            ? (template.StartsWith('/') ? template : "/" + template)
            : Unmatched;
}
