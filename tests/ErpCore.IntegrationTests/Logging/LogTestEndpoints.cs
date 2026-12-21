using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;

namespace ErpCore.IntegrationTests.Logging;

/// <summary>
/// Endpoints that fail on purpose, for the logging tests only. They are chosen in front of the pipeline (routing keeps an endpoint that
/// is already set), so they run through every real middleware of the host, the request line, the exception handler and the
/// authorization included. Each carries a route template like the real endpoints, with the value the failure quotes in a parameter.
/// <list type="bullet">
/// <item><c>/log-test/throw/{marker}</c>: throws an exception whose message is the marker.</item>
/// <item><c>/log-test/parse/{value}</c>: parses the value as a number; the parser's exception quotes it.</item>
/// <item><c>/log-test/aggregate/{marker}</c>: throws an aggregate of two exceptions that carry the marker, one wrapping a third.</item>
/// <item><c>/log-test/outbound/{marker}</c>: calls a host whose name holds the marker; the call fails and the endpoint answers 502.</item>
/// <item><c>/log-test/member/throw/{marker}</c>: the first one, for a signed-in member only.</item>
/// </list>
/// </summary>
internal sealed class LogTestEndpoints : IStartupFilter
{
    private static readonly (string Template, RequestDelegate Handler, bool SignedIn)[] Endpoints =
    [
        ("/log-test/throw/{marker}", context => throw new InvalidOperationException(Value(context, "marker")), false),
        ("/log-test/parse/{value}", context => context.Response.WriteAsync(int.Parse(Value(context, "value"), CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)), false),
        ("/log-test/aggregate/{marker}", context => throw new AggregateException(
            new InvalidOperationException(Value(context, "marker"), new KeyNotFoundException(Value(context, "marker"))),
            new ToStringException(Value(context, "marker"))), false),
        ("/log-test/outbound/{marker}", OutboundAsync, false),
        ("/log-test/member/throw/{marker}", context => throw new InvalidOperationException(Value(context, "marker")), true),
    ];

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((context, nextMiddleware) =>
        {
            foreach (var (template, handler, signedIn) in Endpoints)
            {
                if (Match(template, context.Request.Path.Value ?? string.Empty) is { } values)
                {
                    context.Request.RouteValues = values;
                    var metadata = signedIn ? new EndpointMetadataCollection(new AuthorizeAttribute()) : new EndpointMetadataCollection(new AllowAnonymousAttribute());
                    context.SetEndpoint(new RouteEndpoint(handler, RoutePatternFactory.Parse(template), 0, metadata, template));
                    break;
                }
            }

            return nextMiddleware(context);
        });
        next(app);
    };

    /// <summary>The template's parameters, when every literal segment matches and each parameter has one non-empty segment.</summary>
    private static RouteValueDictionary? Match(string template, string path)
    {
        var expected = template.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var actual = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (expected.Length != actual.Length)
        {
            return null;
        }

        var values = new RouteValueDictionary();
        for (var i = 0; i < expected.Length; i++)
        {
            if (expected[i].StartsWith('{'))
            {
                values[expected[i].Trim('{', '}')] = Uri.UnescapeDataString(actual[i]);
            }
            else if (!string.Equals(expected[i], actual[i], StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
        }

        return values;
    }

    private static string Value(HttpContext context, string name) => (string)context.Request.RouteValues[name]!;

    private static async Task OutboundAsync(HttpContext context)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        try
        {
            await client.GetAsync(new Uri($"http://{Value(context, "marker")}.invalid/{Value(context, "marker")}?{Value(context, "marker")}=1"));
            context.Response.StatusCode = StatusCodes.Status200OK;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            context.Response.StatusCode = StatusCodes.Status502BadGateway;
        }
    }

    /// <summary>An exception that prints more than its message, as a database driver's exception prints the row it refused.</summary>
    internal sealed class ToStringException(string detail) : Exception("refused")
    {
        public override string ToString() => $"{base.ToString()} DETAIL: {detail}";

        public override string? StackTrace => $"   at Detail({detail})";
    }
}
