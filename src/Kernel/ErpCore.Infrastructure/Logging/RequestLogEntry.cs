using System.Collections;
using System.Globalization;

namespace ErpCore.Infrastructure.Logging;

/// <summary>
/// The state of the one line per request: method, route template, status, milliseconds and, when the request failed, the exception's
/// type. Never the path or its query: a path can carry a natural key or text a stranger chose.
/// </summary>
public sealed class RequestLogEntry(string method, string route, int status, double elapsedMs, string? exceptionType)
    : IReadOnlyList<KeyValuePair<string, object?>>
{
    private const string Format = "{Method} {Route} answered {Status} in {ElapsedMs} ms";

    public string Method { get; } = method;

    public string Route { get; } = route;

    public int Status { get; } = status;

    public double ElapsedMs { get; } = elapsedMs;

    public string? ExceptionType { get; } = exceptionType;

    public int Count => 6;

    public KeyValuePair<string, object?> this[int index] => index switch
    {
        0 => new("Method", Method),
        1 => new("Route", Route),
        2 => new("Status", Status),
        3 => new("ElapsedMs", ElapsedMs),
        4 => new("ExceptionType", ExceptionType),
        5 => new("{OriginalFormat}", Format),
        _ => throw new ArgumentOutOfRangeException(nameof(index)),
    };

    public IEnumerator<KeyValuePair<string, object?>> GetEnumerator()
    {
        for (var index = 0; index < Count; index++)
        {
            yield return this[index];
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Method} {Route} answered {Status} in {ElapsedMs} ms");
}
