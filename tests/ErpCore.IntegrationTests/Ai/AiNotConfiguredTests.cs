using System.Net;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Ai;

/// <summary>
/// Criterion 10: the host as it ships, with no provider configured. The assistant is off: a proposal is
/// <c>ai.not_configured</c> and the status says so, without any key-like value.
/// </summary>
public sealed class AiNotConfiguredTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"ai-off-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task Without_a_provider_a_proposal_is_not_configured()
    {
        var response = await _harness.PostJsonAsync(
            AiProposalEndpointTests.Proposals,
            AiProposalEndpointTests.Ask(AiProposalEndpointTests.RoadmapSentence));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("ai.not_configured", AiProposalEndpointTests.Code(await response.Content.ReadAsStringAsync(Ct)));
    }

    [Fact]
    public async Task Without_a_provider_the_status_says_not_configured_and_holds_no_key()
    {
        var response = await _harness.Client.GetAsync("/api/ai/status", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Ct);
        var status = JsonDocument.Parse(body).RootElement;
        Assert.False(status.GetProperty("configured").GetBoolean());
        Assert.Equal(JsonValueKind.Null, status.GetProperty("provider").ValueKind);
        Assert.Equal(JsonValueKind.Null, status.GetProperty("model").ValueKind);
        AiProposalEndpointTests.AssertNoKeyLikeValue(body);
    }
}
