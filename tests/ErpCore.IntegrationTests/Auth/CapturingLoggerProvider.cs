using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// Keeps every log line the host writes, with its category, level, event id and the full text of any exception: what a test reads
/// to prove a line was (or was not) written, and that no line holds a secret. Registered with its own Trace-level filter rule, so
/// it sees everything without turning up the console.
/// </summary>
internal sealed class CapturingLoggerProvider : ILoggerProvider
{
    public ConcurrentQueue<CapturedLog> Lines { get; } = new();

    public ILogger CreateLogger(string categoryName) => new Logger(categoryName, Lines);

    public void Dispose()
    {
    }

    private sealed class Logger(string category, ConcurrentQueue<CapturedLog> lines) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            lines.Enqueue(new CapturedLog(category, logLevel, eventId.Id, formatter(state, exception), exception?.ToString()));
    }
}

internal sealed record CapturedLog(string Category, LogLevel Level, int EventId, string Message, string? Exception)
{
    public string Text => Exception is null ? Message : Message + "\n" + Exception;
}
