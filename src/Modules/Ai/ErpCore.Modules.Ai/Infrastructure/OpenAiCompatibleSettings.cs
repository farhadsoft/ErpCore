using Microsoft.Extensions.Configuration;

namespace ErpCore.Modules.Ai.Infrastructure;

/// <summary>
/// What the <c>openai-compatible</c> provider needs from its configuration section (<c>Ai:Provider</c> for the instance): an absolute
/// http or https endpoint, a model and a key. The key belongs in user-secrets or an environment variable
/// (<c>Ai__Provider__ApiKey</c>), never in a committed file.
/// </summary>
internal sealed record OpenAiCompatibleSettings(Uri Endpoint, string Model, SecretString ApiKey)
{
    /// <summary>The settings, or <c>null</c> when any of the three is missing or the endpoint is not an absolute http(s) URL.</summary>
    public static OpenAiCompatibleSettings? Read(IConfiguration configuration)
    {
        var model = configuration["Model"]?.Trim();
        var key = SecretString.From(configuration["ApiKey"]);
        if (string.IsNullOrEmpty(model) || key is null
            || !Uri.TryCreate(configuration["Endpoint"]?.Trim(), UriKind.Absolute, out var endpoint)
            || (endpoint.Scheme != Uri.UriSchemeHttps && endpoint.Scheme != Uri.UriSchemeHttp))
        {
            return null;
        }

        return new OpenAiCompatibleSettings(endpoint, model, key);
    }
}
