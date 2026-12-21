using System.Text.Json;
using ErpCore.Modules.Ai.Application;
using Microsoft.Extensions.AI;

namespace ErpCore.IntegrationTests.Ai;

/// <summary>
/// The integration tests' own small copy of the Ai test project's double (D2): replays queued replies (tool calls, text, an
/// exception or a stall until released or cancelled) and records every request as text. With nothing queued it answers a short
/// text, which proposes nothing. It never reaches a network.
/// </summary>
internal sealed class ScriptedChatClient : IChatClient
{
    private readonly Lock _gate = new();
    private readonly Queue<Func<CancellationToken, Task<ChatResponse>>> _replies = new();
    private readonly List<string> _requests = [];

    public IReadOnlyList<string> Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _requests];
            }
        }
    }

    /// <summary>Completes when a stalled reply is waiting, so a test acts while the proposal is in flight.</summary>
    public TaskCompletionSource Stalled { get; private set; } = NewSignal();

    /// <summary>Completing it lets a stalled reply go on with the reply queued after it.</summary>
    public TaskCompletionSource Release { get; private set; } = NewSignal();

    public ScriptedChatClient ThenCalls(params (string Name, object Arguments)[] calls)
    {
        Enqueue(_ => Task.FromResult(ToolCalls(calls)));
        return this;
    }

    public ScriptedChatClient ThenText(string text)
    {
        Enqueue(_ => Task.FromResult(Text(text)));
        return this;
    }

    public ScriptedChatClient ThenThrow(Exception exception)
    {
        Enqueue(_ => Task.FromException<ChatResponse>(exception));
        return this;
    }

    /// <summary>Waits for <see cref="Release"/> (or the caller's cancellation), then answers a short text.</summary>
    public ScriptedChatClient ThenStall()
    {
        Stalled = NewSignal();
        Release = NewSignal();
        var stalled = Stalled;
        var release = Release;
        Enqueue(async cancellationToken =>
        {
            stalled.TrySetResult();
            await release.Task.WaitAsync(cancellationToken);
            return Text("Nothing to change.");
        });
        return this;
    }

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Func<CancellationToken, Task<ChatResponse>>? reply;
        lock (_gate)
        {
            _requests.Add(Describe(messages, options));
            _replies.TryDequeue(out reply);
        }

        return reply is null ? Task.FromResult(Text("Nothing to change.")) : reply(cancellationToken);
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private void Enqueue(Func<CancellationToken, Task<ChatResponse>> reply)
    {
        lock (_gate)
        {
            _replies.Enqueue(reply);
        }
    }

    private static ChatResponse Text(string text) => new(new ChatMessage(ChatRole.Assistant, text));

    private static ChatResponse ToolCalls(IEnumerable<(string Name, object Arguments)> calls) =>
        new(new ChatMessage(
            ChatRole.Assistant,
            [.. calls.Select((call, index) => (AIContent)new FunctionCallContent(
                $"call-{index}",
                call.Name,
                JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(call.Arguments))))]));

    /// <summary>Everything the request carried as text: every message's contents and every tool.</summary>
    private static string Describe(IEnumerable<ChatMessage> messages, ChatOptions? options) =>
        string.Join(
            "\n",
            messages.SelectMany(message => message.Contents)
                .Select(content => content switch
                {
                    TextContent text => text.Text,
                    FunctionCallContent call => $"{call.Name} {JsonSerializer.Serialize(call.Arguments)}",
                    FunctionResultContent result => $"{result.CallId} {result.Result}",
                    _ => content.ToString() ?? "",
                })
                .Concat((options?.Tools ?? []).OfType<AIFunctionDeclaration>().Select(tool => $"{tool.Name} {tool.JsonSchema}")));
}

/// <summary>A configured provider for the tests: always the same scripted client, which the source never disposes.</summary>
internal sealed class ScriptedChatClientSource(ScriptedChatClient client) : IChatClientSource
{
    public const string Provider = "scripted";

    public const string Model = "scripted-1";

    public ValueTask<ChatClientLease?> AcquireAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult<ChatClientLease?>(new ChatClientLease(client, Provider, Model, ownsClient: false));
}
