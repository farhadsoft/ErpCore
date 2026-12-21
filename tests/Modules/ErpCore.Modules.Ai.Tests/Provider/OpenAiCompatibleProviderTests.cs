using System.Net;
using System.Text.Json;
using ErpCore.Contracts.V1;
using ErpCore.Modules.Ai.Application;
using ErpCore.Modules.Ai.Infrastructure;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ErpCore.Modules.Ai.Tests.Provider;

/// <summary>
/// Criterion 11: the <c>openai-compatible</c> provider against a canned HTTP handler. It builds a client from
/// <c>Ai:Provider</c> and round-trips a tool call; a missing id, endpoint, model or key means not configured; it makes one attempt
/// within its timeout; and the key reaches neither a log line nor an exception message.
/// </summary>
public sealed class OpenAiCompatibleProviderTests
{
    /// <summary>A made-up value, never a real key: if it shows up anywhere but the Authorization header, the key leaked.</summary>
    internal const string Canary = "canary-7f3e2a91-not-a-real-key";

    private const string Endpoint = "https://llm.example.test/v1";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_tool_call_reply_round_trips_through_the_configured_endpoint_with_the_key_as_bearer()
    {
        var handler = new CannedHandler((_, _) => CannedHandler.ToolCall("add_field", """{"name":"vin","type":"string"}"""));
        using var transport = new OpenAiCompatibleTransport(handler, OpenAiCompatibleTransport.DefaultTimeout);
        var lease = await Source(transport, Settings()).AcquireAsync(Ct);

        Assert.NotNull(lease);
        Assert.Equal(OpenAiCompatibleProvider.Id, lease.ProviderId);
        Assert.Equal("canned-model", lease.ModelId);
        var tool = AIFunctionFactory.CreateDeclaration("add_field", "Adds a field.", JsonDocument.Parse("""
            {"type":"object","properties":{"name":{"type":"string"},"type":{"type":"string"}},"required":["name","type"]}
            """).RootElement);
        var response = await lease.Client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Add a VIN field")], new ChatOptions { Tools = [tool] }, Ct);

        var call = Assert.Single(response.Messages.SelectMany(message => message.Contents).OfType<FunctionCallContent>());
        Assert.Equal("add_field", call.Name);
        Assert.Equal("vin", call.Arguments?["name"]?.ToString());
        var (request, body) = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal($"{Endpoint}/chat/completions", request.RequestUri?.ToString());
        Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
        Assert.Equal(Canary, request.Headers.Authorization?.Parameter);
        var sent = JsonDocument.Parse(body).RootElement;
        Assert.Equal("canned-model", sent.GetProperty("model").GetString());
        Assert.Equal("add_field", sent.GetProperty("tools")[0].GetProperty("function").GetProperty("name").GetString());
        Assert.DoesNotContain(Canary, body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Id", null)]
    [InlineData("Id", "no-such-provider")]
    [InlineData("Endpoint", null)]
    [InlineData("Endpoint", "not a url")]
    [InlineData("Endpoint", "ftp://llm.example.test/v1")]
    [InlineData("Model", null)]
    [InlineData("Model", "  ")]
    [InlineData("ApiKey", null)]
    [InlineData("ApiKey", "")]
    public async Task A_missing_or_invalid_setting_means_not_configured(string key, string? value)
    {
        var handler = new CannedHandler((_, _) => throw new InvalidOperationException("No call is expected."));
        using var transport = new OpenAiCompatibleTransport(handler, OpenAiCompatibleTransport.DefaultTimeout);
        var settings = Settings();
        settings[$"Ai:Provider:{key}"] = value;

        Assert.Null(await Source(transport, settings).AcquireAsync(Ct));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task A_failing_provider_is_called_once_and_never_retried()
    {
        var handler = new CannedHandler((_, _) => CannedHandler.Json(HttpStatusCode.ServiceUnavailable, """{"error":{"message":"busy"}}"""));
        using var transport = new OpenAiCompatibleTransport(handler, OpenAiCompatibleTransport.DefaultTimeout);
        var lease = await Source(transport, Settings()).AcquireAsync(Ct);

        var failure = await Assert.ThrowsAsync<AiProviderException>(() => lease!.Client.GetResponseAsync("Add a VIN field", cancellationToken: Ct));

        Assert.Equal(503, failure.Status);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task A_provider_that_does_not_answer_in_time_fails_after_one_attempt()
    {
        var handler = new CannedHandler((_, _) => throw new InvalidOperationException("Stalls instead.")) { Stall = true };
        using var transport = new OpenAiCompatibleTransport(handler, TimeSpan.FromSeconds(2));
        var lease = await Source(transport, Settings()).AcquireAsync(Ct);

        var failure = await Assert.ThrowsAsync<AiProviderException>(() => lease!.Client.GetResponseAsync("Add a VIN field", cancellationToken: Ct));

        Assert.Null(failure.Status);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public void The_production_handler_follows_no_redirect()
    {
        using var handler = OpenAiCompatibleTransport.CreateHandler();

        Assert.False(handler.AllowAutoRedirect);
    }

    [Theory]
    [InlineData("http://llm.example.test/v1", true)]
    [InlineData("http://localhost:11434/v1", false)]
    [InlineData("http://127.0.0.1:11434/v1", false)]
    [InlineData("https://llm.example.test/v1", false)]
    public async Task Plain_http_to_a_remote_host_is_warned_about(string endpoint, bool warned)
    {
        var handler = new CannedHandler((_, _) => throw new InvalidOperationException("No call is expected."));
        using var transport = new OpenAiCompatibleTransport(handler, OpenAiCompatibleTransport.DefaultTimeout);
        using var logs = new CapturingLoggerProvider();
        using var factory = LoggerFactory.Create(builder => builder.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));
        var settings = Settings();
        settings["Ai:Provider:Endpoint"] = endpoint;

        Assert.NotNull(await Source(transport, settings, factory).AcquireAsync(Ct));

        Assert.Equal(warned, logs.Lines.Any(line => line.Contains("plain http", StringComparison.Ordinal)));
        Assert.All(logs.Lines, line => Assert.DoesNotContain(Canary, line, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_provider_without_a_model_is_warned_about()
    {
        var handler = new CannedHandler((_, _) => throw new InvalidOperationException("No call is expected."));
        using var transport = new OpenAiCompatibleTransport(handler, OpenAiCompatibleTransport.DefaultTimeout);
        using var logs = new CapturingLoggerProvider();
        using var factory = LoggerFactory.Create(builder => builder.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));
        var settings = Settings();
        settings["Ai:Provider:Model"] = null;

        Assert.Null(await Source(transport, settings, factory).AcquireAsync(Ct));

        Assert.Contains(logs.Lines, line => line.Contains("no model", StringComparison.Ordinal));
    }

    [Fact]
    public void The_production_timeout_is_sixty_seconds() =>
        Assert.Equal(TimeSpan.FromSeconds(60), new OpenAiCompatibleTransport().Timeout);

    [Fact]
    public async Task An_error_that_echoes_the_key_and_the_prompt_reaches_no_log_line_or_exception_message()
    {
        var handler = new CannedHandler((request, body) => CannedHandler.Json(
            HttpStatusCode.Unauthorized,
            JsonSerializer.Serialize(new { error = new { message = $"Bad key {request.Headers.Authorization}; you sent {body}" } })));
        using var transport = new OpenAiCompatibleTransport(handler, OpenAiCompatibleTransport.DefaultTimeout);
        using var logs = new CapturingLoggerProvider();
        using var factory = LoggerFactory.Create(builder => builder.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));
        var lease = await Source(transport, Settings(), factory).AcquireAsync(Ct);

        var failure = await Assert.ThrowsAsync<AiProviderException>(
            () => lease!.Client.GetResponseAsync("Add a field named secret-prompt-marker", cancellationToken: Ct));

        Assert.Equal(401, failure.Status);
        Assert.Null(failure.InnerException);
        Assert.DoesNotContain(Canary, failure.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("secret-prompt-marker", failure.ToString(), StringComparison.Ordinal);
        Assert.NotEmpty(logs.Lines);
        Assert.All(logs.Lines, line =>
        {
            Assert.DoesNotContain(Canary, line, StringComparison.Ordinal);
            Assert.DoesNotContain("secret-prompt-marker", line, StringComparison.Ordinal);
        });
        Assert.Contains(logs.Lines, line => line.Contains("HTTP status 401", StringComparison.Ordinal));
    }

    [Fact]
    public void A_secret_string_prints_and_serialises_redacted()
    {
        var secret = SecretString.From(Canary)!;

        Assert.Equal("[redacted]", secret.ToString());
        Assert.Equal("[redacted]", $"{secret}");
        Assert.Equal("""{"Key":"[redacted]"}""", JsonSerializer.Serialize(new { Key = secret }));
        Assert.Equal(Canary, secret.Reveal());
        Assert.Null(SecretString.From("  "));
    }

    [Fact]
    public void The_settings_print_without_the_key()
    {
        var settings = OpenAiCompatibleSettings.Read(new ConfigurationBuilder().AddInMemoryCollection(Settings()).Build().GetSection("Ai:Provider"))!;

        Assert.DoesNotContain(Canary, settings.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Canary, JsonSerializer.Serialize(settings), StringComparison.Ordinal);
    }

    internal static Dictionary<string, string?> Settings() => new()
    {
        ["Ai:Provider:Id"] = OpenAiCompatibleProvider.Id,
        ["Ai:Provider:Endpoint"] = Endpoint,
        ["Ai:Provider:Model"] = "canned-model",
        ["Ai:Provider:ApiKey"] = Canary,
    };

    private static InstanceChatClientSource Source(
        OpenAiCompatibleTransport transport, Dictionary<string, string?> settings, ILoggerFactory? loggers = null)
    {
        loggers ??= NullLoggerFactory.Instance;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        IAiModelProvider[] providers = [new OpenAiCompatibleProvider(transport, loggers.CreateLogger<OpenAiCompatibleProvider>())];
        return new InstanceChatClientSource(configuration, providers, loggers.CreateLogger<InstanceChatClientSource>());
    }
}
