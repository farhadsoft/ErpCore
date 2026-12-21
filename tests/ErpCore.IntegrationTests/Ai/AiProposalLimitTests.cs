using System.Net;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Ai.Application;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ErpCore.IntegrationTests.Ai;

/// <summary>
/// Criterion 10 and start note E: the per-user hourly limit, the per-company daily cap and the one-in-flight rule,
/// crossed with a clock the test moves, never with a wait. The limiter gets its own <see cref="FakeClock"/>, so moving it an hour
/// does not age the test's sign-in. The company cap is lowered to 12 here so two members reach it.
/// </summary>
public sealed class AiProposalLimitTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const int CompanyCap = 12;

    private readonly ScriptedChatClient _model = new();

    private readonly FakeClock _clock = new();

    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(
            postgres,
            settings: new Dictionary<string, string?> { ["Ai__Limits__ProposalsPerCompanyPerDay"] = $"{CompanyCap}" },
            configureServices: services =>
            {
                services.AddSingleton<IChatClientSource>(new ScriptedChatClientSource(_model));
                services.AddSingleton(provider => new ProposalLimiter(provider.GetRequiredService<IOptions<AiLimits>>(), _clock));
            });
        await _harness.InitializeAsync();
        var admin = $"ai-limit-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task The_eleventh_request_in_an_hour_is_429_with_retry_after_and_another_user_is_unaffected()
    {
        for (var i = 0; i < 10; i++)
        {
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await AskAsync(_harness.Client)).StatusCode);
            _clock.Advance(TimeSpan.FromMinutes(1));
        }

        var eleventh = await AskAsync(_harness.Client);
        Assert.Equal(HttpStatusCode.TooManyRequests, eleventh.StatusCode);
        Assert.Equal("ai.rate_limited", AiProposalEndpointTests.Code(await eleventh.Content.ReadAsStringAsync(Ct)));

        // The oldest request is 10 minutes old, so the first slot frees in 50 minutes.
        Assert.Equal(TimeSpan.FromMinutes(50), eleventh.Headers.RetryAfter?.Delta);
        var calls = _model.Requests.Count;

        using var colleague = await AdminAsync();
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await AskAsync(colleague)).StatusCode);
        Assert.True(_model.Requests.Count > calls);

        // Once the oldest request leaves the window, the first user may ask again.
        _clock.Advance(TimeSpan.FromMinutes(50));
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await AskAsync(_harness.Client)).StatusCode);
    }

    [Fact]
    public async Task The_company_cap_holds_for_every_member_for_a_day()
    {
        using var colleague = await AdminAsync();
        for (var i = 0; i < 10; i++)
        {
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await AskAsync(_harness.Client)).StatusCode);
        }

        for (var i = 10; i < CompanyCap; i++)
        {
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await AskAsync(colleague)).StatusCode);
        }

        // The colleague has used 2 of 10 this hour, but the company has used its 12.
        var refused = await AskAsync(colleague);
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal(TimeSpan.FromDays(1), refused.Headers.RetryAfter?.Delta);

        _clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(HttpStatusCode.TooManyRequests, (await AskAsync(colleague)).StatusCode);

        _clock.Advance(TimeSpan.FromHours(22));
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await AskAsync(colleague)).StatusCode);
    }

    [Fact]
    public async Task One_proposal_in_flight_per_user()
    {
        _model.ThenStall();
        var first = AskAsync(_harness.Client);
        await _model.Stalled.Task.WaitAsync(TestTimeouts.Default, Ct);

        var second = await AskAsync(_harness.Client);
        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.Equal("ai.rate_limited", AiProposalEndpointTests.Code(await second.Content.ReadAsStringAsync(Ct)));
        Assert.Equal(TimeSpan.FromSeconds(1), second.Headers.RetryAfter?.Delta);

        // Another member of the company is not held up by it.
        using var colleague = await AdminAsync();
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await AskAsync(colleague)).StatusCode);

        _model.Release.TrySetResult();
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await first).StatusCode);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await AskAsync(_harness.Client)).StatusCode);
    }

    [Fact]
    public async Task The_slot_is_released_after_a_provider_failure()
    {
        _model.ThenThrow(new InvalidOperationException("provider down"));
        Assert.Equal(HttpStatusCode.BadGateway, (await AskAsync(_harness.Client)).StatusCode);

        Assert.Equal(0, Limiter.InFlightCount);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await AskAsync(_harness.Client)).StatusCode);
    }

    [Fact]
    public async Task The_slot_is_released_after_a_cancelled_call()
    {
        _model.ThenStall();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var token = await BffHarness.XsrfTokenAsync(_harness.Client);
        using var request = new HttpRequestMessage(HttpMethod.Post, AiProposalEndpointTests.Proposals)
        {
            Content = System.Net.Http.Json.JsonContent.Create(AiProposalEndpointTests.Ask(AiProposalEndpointTests.RoadmapSentence)),
        };
        request.Headers.Add("X-XSRF-TOKEN", token);
        var call = _harness.Client.SendAsync(request, cancel.Token);
        await _model.Stalled.Task.WaitAsync(TestTimeouts.Default, Ct);
        Assert.Equal(1, Limiter.InFlightCount);

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);

        // The server sees the disconnect on its own thread: wait for the slot, bounded, instead of a fixed delay.
        await Eventually.UntilAsync(
            _ => Task.FromResult(Limiter.InFlightCount),
            count => count == 0,
            "the in-flight slot of the cancelled proposal is released",
            Ct);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await AskAsync(_harness.Client)).StatusCode);
    }

    private ProposalLimiter Limiter => _harness.Factory.Services.GetRequiredService<ProposalLimiter>();

    private static Task<HttpResponseMessage> AskAsync(HttpClient browser) =>
        BffHarness.PostJsonAsync(
            browser,
            AiProposalEndpointTests.Proposals,
            AiProposalEndpointTests.Ask(AiProposalEndpointTests.RoadmapSentence));

    /// <summary>A second admin of the same company, signed in in a browser of their own.</summary>
    private async Task<HttpClient> AdminAsync()
    {
        var email = $"ai-admin-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(email, ["Admin"])).StatusCode);
        await _harness.AcceptInvitationAsync(email);
        var browser = _harness.NewBrowser();
        await BffHarness.LoginAsync(browser, email);
        return browser;
    }
}
