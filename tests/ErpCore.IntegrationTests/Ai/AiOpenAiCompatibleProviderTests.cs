using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Ai.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace ErpCore.IntegrationTests.Ai;

/// <summary>
/// Criterion 11: the host as it ships, configured for the <c>openai-compatible</c> provider through environment
/// variables, with a canned HTTP handler where the provider would be: no real key and no model call. The status names provider and
/// model, a tool-call reply becomes a proposal, and the canary key is absent from every answer and every log line.
/// </summary>
public sealed class AiOpenAiCompatibleProviderTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    /// <summary>A made-up value, never a real key: it may appear in the Authorization header the canned handler sees, and nowhere else.</summary>
    private const string Canary = "canary-5b1d9e44-not-a-real-provider-credential";

    private readonly Queue<Func<HttpRequestMessage, string, HttpResponseMessage>> _replies = new();
    private readonly List<(HttpRequestMessage Request, string Body)> _requests = [];
    private readonly LogCapture _logs = new();

    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(
            postgres,
            settings: new Dictionary<string, string?>
            {
                ["Ai__Provider__Id"] = OpenAiCompatibleProvider.Id,
                ["Ai__Provider__Endpoint"] = "https://llm.example.test/v1",
                ["Ai__Provider__Model"] = "canned-model",
                ["Ai__Provider__ApiKey"] = Canary,
            },
            configureServices: services =>
            {
                services.RemoveAll<OpenAiCompatibleTransport>();
                services.AddSingleton(new OpenAiCompatibleTransport(new Canned(this), OpenAiCompatibleTransport.DefaultTimeout));
                services.AddSingleton<ILoggerProvider>(_logs);
            });
        await _harness.InitializeAsync();
        var admin = $"ai-openai-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task The_status_names_the_configured_provider_and_model_and_holds_no_key()
    {
        var response = await _harness.Client.GetAsync("/api/ai/status", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Ct);
        var status = JsonDocument.Parse(body).RootElement;
        Assert.True(status.GetProperty("configured").GetBoolean());
        Assert.Equal(OpenAiCompatibleProvider.Id, status.GetProperty("provider").GetString());
        Assert.Equal("canned-model", status.GetProperty("model").GetString());
        Assert.DoesNotContain(Canary, body, StringComparison.Ordinal);
        AiProposalEndpointTests.AssertNoKeyLikeValue(body);
        Assert.Empty(_requests);
    }

    [Fact]
    public async Task A_tool_call_reply_from_the_provider_becomes_a_proposal()
    {
        _replies.Enqueue((_, _) => ToolCall("add_custom_field", AiProposalEndpointTests.VinCall));
        _replies.Enqueue((_, _) => Text("Added a VIN field."));

        var response = await _harness.PostJsonAsync(AiProposalEndpointTests.Proposals, AiProposalEndpointTests.Ask(AiProposalEndpointTests.RoadmapSentence));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var proposal = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("Added a VIN field.", proposal.GetProperty("rationale").GetString());
        var operation = Assert.Single(proposal.GetProperty("patch").EnumerateArray());
        Assert.Equal("x_vin", operation.GetProperty("value").GetProperty("name").GetString());
        Assert.Equal(2, _requests.Count);
        Assert.All(_requests, request =>
        {
            Assert.Equal("https://llm.example.test/v1/chat/completions", request.Request.RequestUri?.ToString());
            Assert.Equal(Canary, request.Request.Headers.Authorization?.Parameter);
            Assert.DoesNotContain(Canary, request.Body, StringComparison.Ordinal);
        });
        AssertNoCanaryLogged();
    }

    [Fact]
    public async Task A_provider_error_that_echoes_the_key_is_502_and_the_key_reaches_no_answer_or_log_line()
    {
        _replies.Enqueue((request, body) => Json(
            HttpStatusCode.Unauthorized,
            JsonSerializer.Serialize(new { error = new { message = $"Incorrect credential {request.Headers.Authorization}; request {body}" } })));

        var response = await _harness.PostJsonAsync(AiProposalEndpointTests.Proposals, AiProposalEndpointTests.Ask(AiProposalEndpointTests.RoadmapSentence));

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        var answer = await response.Content.ReadAsStringAsync(Ct);
        Assert.Equal("ai.provider_unavailable", AiProposalEndpointTests.Code(answer));
        Assert.DoesNotContain(Canary, answer, StringComparison.Ordinal);
        Assert.DoesNotContain("Incorrect credential", answer, StringComparison.Ordinal);
        Assert.Single(_requests);
        AssertNoCanaryLogged();
        Assert.Contains(_logs.Lines, line => line.Contains("HTTP status 401", StringComparison.Ordinal));
    }

    private void AssertNoCanaryLogged()
    {
        Assert.NotEmpty(_logs.Lines);
        Assert.All(_logs.Lines, line =>
        {
            Assert.DoesNotContain(Canary, line, StringComparison.Ordinal);
            Assert.DoesNotContain("Incorrect credential", line, StringComparison.Ordinal);
        });
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Text(string text) => Json(HttpStatusCode.OK, JsonSerializer.Serialize(new
    {
        id = "chatcmpl-canned-text",
        @object = "chat.completion",
        created = 1765600000,
        model = "canned-model",
        choices = new[] { new { index = 0, finish_reason = "stop", message = new { role = "assistant", content = text } } },
        usage = new { prompt_tokens = 20, completion_tokens = 5, total_tokens = 25 },
    }));

    private static HttpResponseMessage ToolCall(string tool, object arguments) => Json(HttpStatusCode.OK, JsonSerializer.Serialize(new
    {
        id = "chatcmpl-canned-tool",
        @object = "chat.completion",
        created = 1765600000,
        model = "canned-model",
        choices = new[]
        {
            new
            {
                index = 0,
                finish_reason = "tool_calls",
                message = new
                {
                    role = "assistant",
                    content = (string?)null,
                    tool_calls = new[] { new { id = "call_1", type = "function", function = new { name = tool, arguments = JsonSerializer.Serialize(arguments) } } },
                },
            },
        },
        usage = new { prompt_tokens = 20, completion_tokens = 9, total_tokens = 29 },
    }));

    /// <summary>Answers each provider request with the next queued reply, after recording it.</summary>
    private sealed class Canned(AiOpenAiCompatibleProviderTests test) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Func<HttpRequestMessage, string, HttpResponseMessage> reply;
            lock (test._requests)
            {
                test._requests.Add((request, body));
                reply = test._replies.Count > 0
                    ? test._replies.Dequeue()
                    : (_, _) => throw new InvalidOperationException("The test queued no reply for this provider call.");
            }

            return reply(request, body);
        }
    }

    /// <summary>Every log line of the host, formatted, with its state and exception text.</summary>
    private sealed class LogCapture : ILoggerProvider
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

        private sealed class Logger(LogCapture owner, string category) : ILogger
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
}
