using ErpCore.Contracts.V1;
using ErpCore.Modules.Ai.Application;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace ErpCore.Modules.Ai.Infrastructure;

/// <summary>
/// The instance's model provider (Design 7): section <c>Ai:Provider</c> names a provider by <c>Id</c> plus its
/// <c>Endpoint</c>, <c>Model</c> and <c>ApiKey</c>, and the provider of that id comes from DI (core's <c>openai-compatible</c>, or a
/// plugin's). No id, an unknown id, no model, or settings the provider finds incomplete: nothing, and the assistant is off.
/// </summary>
internal sealed partial class InstanceChatClientSource(
    IConfiguration configuration,
    IEnumerable<IAiModelProvider> providers,
    ILogger<InstanceChatClientSource> logger) : IChatClientSource
{
    public const string Section = "Ai:Provider";

    public ValueTask<ChatClientLease?> AcquireAsync(CancellationToken cancellationToken)
    {
        var section = configuration.GetSection(Section);
        var id = section["Id"]?.Trim();
        var model = section["Model"]?.Trim();
        if (string.IsNullOrEmpty(id))
        {
            return ValueTask.FromResult<ChatClientLease?>(null);
        }

        if (string.IsNullOrEmpty(model))
        {
            Log.NoModel(logger, id);
            return ValueTask.FromResult<ChatClientLease?>(null);
        }

        var provider = providers.FirstOrDefault(candidate => string.Equals(candidate.ProviderId, id, StringComparison.OrdinalIgnoreCase));
        if (provider is null)
        {
            Log.UnknownProvider(logger, id);
            return ValueTask.FromResult<ChatClientLease?>(null);
        }

        if (provider is IAiProviderSettingsCheck check && !check.IsConfigured(section))
        {
            Log.IncompleteSettings(logger, provider.ProviderId);
            return ValueTask.FromResult<ChatClientLease?>(null);
        }

        if (Uri.TryCreate(section["Endpoint"]?.Trim(), UriKind.Absolute, out var endpoint)
            && endpoint.Scheme == Uri.UriSchemeHttp && !endpoint.IsLoopback)
        {
            Log.PlainHttp(logger, provider.ProviderId, endpoint.Host);
        }

        return ValueTask.FromResult<ChatClientLease?>(
            new ChatClientLease(provider.CreateChatClient(section), provider.ProviderId, model, ownsClient: true));
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Ai:Provider names provider {ProviderId} but no model; the assistant is off")]
        public static partial void NoModel(ILogger logger, string providerId);

        [LoggerMessage(
            Level = LogLevel.Warning,
            Message = "Ai:Provider for {ProviderId} uses plain http to {Host}: the key and the prompt cross the network unencrypted")]
        public static partial void PlainHttp(ILogger logger, string providerId, string host);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Ai:Provider names provider {ProviderId}, which is not registered; the assistant is off")]
        public static partial void UnknownProvider(ILogger logger, string providerId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Ai:Provider for {ProviderId} lacks an endpoint, a model or a key; the assistant is off")]
        public static partial void IncompleteSettings(ILogger logger, string providerId);
    }
}
