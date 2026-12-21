using System.Text.Json;
using Microsoft.Extensions.AI;

namespace ErpCore.Modules.Ai.Tests.Assistant;

/// <summary>
/// The test double of D2: replays queued replies (text, tool calls or an exception), records every request it gets
/// (messages, tools and options, copied as they were sent) and never reaches a network. An "endless" client answers every call
/// with one more tool call, up to a hard stop so a missing round-trip bound fails the test instead of hanging it.
/// </summary>
internal sealed class ScriptedChatClient : IChatClient
{
    public const int HardStop = 50;

    private readonly Queue<Func<ChatResponse>> _replies = new();
    private readonly bool _endless;

    public ScriptedChatClient(bool endless = false) => _endless = endless;

    public List<RecordedRequest> Requests { get; } = [];

    public int Calls => Requests.Count;

    public ScriptedChatClient ThenCalls(params (string Name, object Arguments)[] calls)
    {
        _replies.Enqueue(() => ToolCalls(calls));
        return this;
    }

    public ScriptedChatClient ThenText(string text)
    {
        _replies.Enqueue(() => new ChatResponse(new ChatMessage(ChatRole.Assistant, text))
        {
            Usage = new UsageDetails { InputTokenCount = 100, OutputTokenCount = 10 },
        });
        return this;
    }

    public ScriptedChatClient ThenThrow(Exception exception)
    {
        _replies.Enqueue(() => throw exception);
        return this;
    }

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Requests.Add(new RecordedRequest([.. messages.Select(message => message.Clone())], options?.Clone()));
        if (Calls > HardStop)
        {
            throw new InvalidOperationException($"The scripted client was called more than {HardStop} times.");
        }

        if (_endless)
        {
            return Task.FromResult(ToolCalls([("set_entity_label", new { label = new { en = $"Part {Calls}" } })]));
        }

        return _replies.TryDequeue(out var reply)
            ? Task.FromResult(reply())
            : throw new InvalidOperationException("The scripted client has no reply left.");
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }

    private ChatResponse ToolCalls(IEnumerable<(string Name, object Arguments)> calls) =>
        new(new ChatMessage(
            ChatRole.Assistant,
            [.. calls.Select((call, index) => (AIContent)new FunctionCallContent(
                $"call-{Calls}-{index}",
                call.Name,
                JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(call.Arguments))))]))
        {
            Usage = new UsageDetails { InputTokenCount = 100, OutputTokenCount = 20 },
        };
}

/// <summary>One request as the assistant sent it.</summary>
internal sealed record RecordedRequest(IReadOnlyList<ChatMessage> Messages, ChatOptions? Options)
{
    /// <summary>Everything in the request as text: every message's contents and every tool's name, description and schema.</summary>
    public string AllText() =>
        string.Join(
            "\n",
            Messages.SelectMany(message => message.Contents).Select(Describe)
                .Concat((Options?.Tools ?? []).OfType<AIFunctionDeclaration>().Select(tool => $"{tool.Name} {tool.Description} {tool.JsonSchema}")));

    private static string Describe(AIContent content) => content switch
    {
        TextContent text => text.Text,
        FunctionCallContent call => $"{call.Name} {JsonSerializer.Serialize(call.Arguments)}",
        FunctionResultContent result => $"{result.CallId} {result.Result}",
        _ => content.ToString() ?? "",
    };
}
