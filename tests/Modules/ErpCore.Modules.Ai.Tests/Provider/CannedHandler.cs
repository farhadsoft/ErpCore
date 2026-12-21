using System.Net;
using System.Text;
using Microsoft.Extensions.Logging;

namespace ErpCore.Modules.Ai.Tests.Provider;

/// <summary>
/// The network of these tests (criterion 11): no real key and no model call. Each request is recorded and answered
/// from <see cref="Respond"/>, or never, when <see cref="Stall"/> is set, until the caller gives up.
/// </summary>
internal sealed class CannedHandler(Func<HttpRequestMessage, string, HttpResponseMessage> respond) : HttpMessageHandler
{
    public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

    public bool Stall { get; init; }

    public Func<HttpRequestMessage, string, HttpResponseMessage> Respond { get; } = respond;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (Stall)
        {
            lock (Requests)
            {
                Requests.Add((request, string.Empty));
            }

            var never = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var registration = cancellationToken.Register(() => never.TrySetCanceled(cancellationToken));
            return await never.Task;
        }

        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        lock (Requests)
        {
            Requests.Add((request, body));
        }

        return Respond(request, body);
    }

    public static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    /// <summary>A chat completion whose one choice calls <paramref name="tool"/> with <paramref name="argumentsJson"/>.</summary>
    public static HttpResponseMessage ToolCall(string tool, string argumentsJson) => Json(HttpStatusCode.OK, $$"""
        {
          "id": "chatcmpl-canned",
          "object": "chat.completion",
          "created": 1765600000,
          "model": "canned-model",
          "choices": [{
            "index": 0,
            "finish_reason": "tool_calls",
            "message": {
              "role": "assistant",
              "content": null,
              "tool_calls": [{
                "id": "call_1",
                "type": "function",
                "function": { "name": "{{tool}}", "arguments": {{System.Text.Json.JsonSerializer.Serialize(argumentsJson)}} }
              }]
            }
          }],
          "usage": { "prompt_tokens": 12, "completion_tokens": 7, "total_tokens": 19 }
        }
        """);
}

/// <summary>Every log line written, formatted, with its exception's text, so a test can look for a canary in all of it.</summary>
internal sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly List<string> _lines = [];

    public IReadOnlyList<string> Lines
    {
        get
        {
            lock (_lines)
            {
                return [.. _lines];
            }
        }
    }

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void Dispose()
    {
    }

    private sealed class Logger(CapturingLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var line = $"{category} {logLevel}: {formatter(state, exception)} {state} {exception}";
            lock (owner._lines)
            {
                owner._lines.Add(line);
            }
        }
    }
}
