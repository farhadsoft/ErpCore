using Microsoft.Extensions.AI;

namespace ErpCore.Modules.Ai.Application;

/// <summary>
/// The provider seam (Design 7): where the assistant gets a model client from. 6.1 ships an instance-level source (PR 6);
/// 6.2 puts a per-company source in front of it. The assistant never knows where a key came from. <c>null</c> means no provider is
/// configured and the assistant is off.
/// </summary>
internal interface IChatClientSource
{
    ValueTask<ChatClientLease?> AcquireAsync(CancellationToken cancellationToken);
}

/// <summary>A model client for one proposal, with the provider and model ids the log line names. Disposing it releases the client.</summary>
internal sealed class ChatClientLease(IChatClient client, string providerId, string modelId, bool ownsClient) : IDisposable
{
    public IChatClient Client { get; } = client ?? throw new ArgumentNullException(nameof(client));

    public string ProviderId { get; } = providerId;

    public string ModelId { get; } = modelId;

    public void Dispose()
    {
        if (ownsClient)
        {
            Client.Dispose();
        }
    }
}

/// <summary>The default source until a provider is configured: none. The feature is off and no fake ever answers.</summary>
internal sealed class UnconfiguredChatClientSource : IChatClientSource
{
    public ValueTask<ChatClientLease?> AcquireAsync(CancellationToken cancellationToken) => ValueTask.FromResult<ChatClientLease?>(null);
}
