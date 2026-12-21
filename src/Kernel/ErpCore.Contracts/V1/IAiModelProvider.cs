using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

namespace ErpCore.Contracts.V1;

/// <summary>Supplies a provider-specific <see cref="IChatClient"/> (bring your own key).</summary>
public interface IAiModelProvider
{
    string ProviderId { get; }

    IChatClient CreateChatClient(IConfiguration configuration);
}
