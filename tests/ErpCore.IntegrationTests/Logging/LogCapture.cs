using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;

namespace ErpCore.IntegrationTests.Logging;

/// <summary>
/// Every line the host's console would print, captured in memory: a logger provider that writes each record through the console
/// formatter the host's configuration selects (<c>Logging:Console:FormatterName</c>), with the host's scopes, exactly as the console
/// provider does. It sits behind the same level filters as the console, so what it holds is what the shipped settings let through.
/// <see cref="Console.SetOut"/> is not used: it is global to the process, and other test classes run their hosts at the same time.
/// </summary>
internal sealed class LogCapture : ILoggerProvider, ISupportExternalScope
{
    private readonly ConcurrentQueue<CapturedLine> _lines = new();

    private ConsoleFormatter? _formatter;

    private IExternalScopeProvider? _scopes;

    /// <summary>The name of the formatter the host's configuration selected.</summary>
    public string FormatterName => Formatter.Name;

    public IReadOnlyList<CapturedLine> Lines => [.. _lines];

    /// <summary>Everything printed, as one text: what a search through the container's log would see.</summary>
    public string Text => string.Join('\n', _lines.Select(line => line.Text));

    private ConsoleFormatter Formatter => _formatter ?? throw new InvalidOperationException("The capture was not registered with a host.");

    /// <summary>Adds the capture to a host's services; the formatter is the one the host's configuration names.</summary>
    public void Register(IServiceCollection services) =>
        services.AddSingleton<ILoggerProvider>(provider =>
        {
            var name = provider.GetRequiredService<IOptionsMonitor<ConsoleLoggerOptions>>().CurrentValue.FormatterName
                ?? ConsoleFormatterNames.Simple;
            _formatter = provider.GetServices<ConsoleFormatter>().Single(formatter => formatter.Name == name);
            return this;
        });

    /// <summary>The captured lines as JSON; a line that is not one JSON object fails the test with the line itself.</summary>
    public IReadOnlyList<JsonElement> Json() =>
        [.. Lines.Select(line =>
        {
            try
            {
                using var document = JsonDocument.Parse(line.Text);
                return document.RootElement.ValueKind == JsonValueKind.Object
                    ? document.RootElement.Clone()
                    : throw new Xunit.Sdk.XunitException($"Not one JSON object: {line.Text}");
            }
            catch (JsonException)
            {
                throw new Xunit.Sdk.XunitException($"Not one JSON line: {line.Text}");
            }
        })];

    /// <summary>The JSON lines of one category.</summary>
    public IReadOnlyList<JsonElement> Json(string category) =>
        [.. Json().Where(line => line.TryGetProperty("category", out var value) && value.GetString() == category)];

    public void Clear() => _lines.Clear();

    public ILogger CreateLogger(string categoryName) => new CaptureLogger(this, categoryName);

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

    public void Dispose()
    {
    }

    private sealed class CaptureLogger(LogCapture capture, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull =>
            capture._scopes?.Push(state);

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            using var writer = new StringWriter();
            capture.Formatter.Write(new LogEntry<TState>(logLevel, category, eventId, state, exception, formatter), capture._scopes, writer);
            var text = writer.ToString().TrimEnd('\r', '\n');
            if (text.Length > 0)
            {
                capture._lines.Enqueue(new CapturedLine(category, logLevel, eventId.Id, text));
            }
        }
    }
}

/// <summary>One printed line, with the record facts a test filters by.</summary>
internal sealed record CapturedLine(string Category, LogLevel Level, int EventId, string Text);
