using System.ClientModel;
using System.ClientModel.Primitives;
using ErpCore.Contracts.V1;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OpenAI;

namespace ErpCore.Modules.Ai.Infrastructure;

/// <summary>
/// The one model provider core ships (D1): any server that speaks the OpenAI chat completions API with tool calls, such as
/// OpenAI or a local Ollama. One attempt, no retry, a 60 s timeout, and failures reduced to their status.
/// </summary>
internal sealed class OpenAiCompatibleProvider(
    OpenAiCompatibleTransport transport, ILogger<OpenAiCompatibleProvider> logger) : IAiModelProvider, IAiProviderSettingsCheck
{
    public const string Id = "openai-compatible";

    public string ProviderId => Id;

    public bool IsConfigured(IConfiguration configuration) => OpenAiCompatibleSettings.Read(configuration) is not null;

    public IChatClient CreateChatClient(IConfiguration configuration)
    {
        var settings = OpenAiCompatibleSettings.Read(configuration)
            ?? throw new InvalidOperationException($"The {Id} provider needs an endpoint, a model and a key.");

        var options = new OpenAIClientOptions
        {
            Endpoint = settings.Endpoint,
            Transport = new HttpClientPipelineTransport(transport.Client),
            RetryPolicy = new ClientRetryPolicy(maxRetries: 0),
            NetworkTimeout = transport.Timeout,
        };
        var client = new OpenAIClient(new ApiKeyCredential(settings.ApiKey.Reveal()), options)
            .GetChatClient(settings.Model)
            .AsIChatClient();
        return new ProviderFailureChatClient(client, Id, logger);
    }
}

/// <summary>A provider that can tell whether its settings are complete; the source treats an incomplete one as not configured.</summary>
internal interface IAiProviderSettingsCheck
{
    bool IsConfigured(IConfiguration configuration);
}
