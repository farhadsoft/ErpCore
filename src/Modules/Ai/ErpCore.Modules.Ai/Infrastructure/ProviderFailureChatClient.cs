using System.ClientModel;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace ErpCore.Modules.Ai.Infrastructure;

/// <summary>
/// A provider failure as its type and HTTP status only (Design 8). A provider's error body can echo the prompt or part of the
/// key, and SDK exceptions carry that body in their message, so every failure other than the caller's own cancellation becomes an
/// <see cref="AiProviderException"/> without the original message or inner exception, and the log line holds the original type and
/// the status only.
/// </summary>
internal sealed partial class ProviderFailureChatClient(IChatClient inner, string providerId, ILogger logger) : DelegatingChatClient(inner)
{
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.GetResponseAsync(messages, options, cancellationToken);
        }
        catch (Exception exception) when (Translate(exception, cancellationToken) is { } failure)
        {
            throw failure;
        }
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await using var updates = base.GetStreamingResponseAsync(messages, options, cancellationToken).GetAsyncEnumerator(cancellationToken);
        while (true)
        {
            ChatResponseUpdate update;
            try
            {
                if (!await updates.MoveNextAsync())
                {
                    yield break;
                }

                update = updates.Current;
            }
            catch (Exception exception) when (Translate(exception, cancellationToken) is { } failure)
            {
                throw failure;
            }

            yield return update;
        }
    }

    private AiProviderException? Translate(Exception exception, CancellationToken cancellationToken)
    {
        if (exception is AiProviderException || (exception is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            return null;
        }

        int? status = exception is ClientResultException { Status: > 0 } result ? result.Status : null;
        Log.Failed(logger, providerId, exception.GetType().Name, status);
        return new AiProviderException(status);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "AI provider {ProviderId} call failed: {ExceptionType}, HTTP status {Status}")]
        public static partial void Failed(ILogger logger, string providerId, string exceptionType, int? status);
    }
}

/// <summary>A model provider call failed. The message names the HTTP status, if there was one, and nothing the provider wrote.</summary>
#pragma warning disable CA1032 // Only ProviderFailureChatClient creates it, always with a status or none.
internal sealed class AiProviderException(int? status)
    : Exception(status is { } code ? $"The AI provider answered HTTP {code}." : "The AI provider did not answer.")
#pragma warning restore CA1032
{
    public int? Status { get; } = status;
}
