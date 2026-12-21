using System.Net;
using System.Text.RegularExpressions;
using ErpCore.Infrastructure.Logging;
using ErpCore.IntegrationTests.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Logging;

/// <summary>
/// The sign-in paths with the shipped log levels of a production host: a sign-up, a sign-in with a wrong password, an authorize call,
/// a code redeemed at the token endpoint and a refresh, each with markers where a person or a client types (company, e-mail, password,
/// client id, redirect, state, code, refresh token), leave no marker in the console log or in what reaches an OTLP collector. A signed-in
/// member's failing request writes company, user and trace id on its error line; the host's own refresh refusal names the code only.
/// </summary>
public sealed class SignInLogTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static BffHarness Harness(PostgresFixture postgres, LogCapture log, IReadOnlyDictionary<string, string?>? settings = null) =>
        new(
            postgres,
            settings,
            services =>
            {
                log.Register(services);
                services.AddSingleton<IStartupFilter, LogTestEndpoints>();
            },
            environment: "Production");

    [Fact]
    public async Task Sign_in_paths_with_markers_leave_none_in_the_log_or_the_collector()
    {
        await using var receiver = await OtlpReceiver.StartAsync();
        var log = new LogCapture();
        var markers = new Dictionary<string, string>
        {
            ["company"] = RequestLogTests.Marker("company"),
            ["email"] = RequestLogTests.Marker("email"),
            ["password"] = RequestLogTests.Marker("Pw1!"),
            ["clientId"] = RequestLogTests.Marker("client"),
            ["redirect"] = RequestLogTests.Marker("redirect"),
            ["state"] = RequestLogTests.Marker("state"),
            ["code"] = RequestLogTests.Marker("code"),
            ["refresh"] = RequestLogTests.Marker("refresh"),
        };
        var email = $"{markers["email"]}@example.com";

        await using (var harness = Harness(postgres, log, receiver.Settings))
        {
            await harness.InitializeAsync();

            // Sign-up with the company's name, then a sign-in with the wrong password.
            await harness.SignUpAsync(email, markers["company"]);
            await harness.ConfirmAsync(email);
            var wrong = await harness.PostLoginAsync(email, markers["password"]);
            Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);

            // An authorize call for a client that does not exist, with a redirect and a state of the caller's choosing.
            await harness.Client.GetAsync(
                $"/connect/authorize?client_id={markers["clientId"]}&redirect_uri=https%3A%2F%2F{markers["redirect"]}.example%2Fcb"
                + $"&response_type=code&scope=openid&state={markers["state"]}&code_challenge={markers["state"]}&code_challenge_method=S256",
                Ct);

            // A code and a refresh token that were never issued.
            var token = await harness.PostTokenAsync(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["client_id"] = TestCallbacks.PkceClientId,
                ["redirect_uri"] = TestCallbacks.RedirectUri,
                ["code"] = markers["code"],
                ["code_verifier"] = markers["code"] + markers["code"],
            });
            Assert.Equal(HttpStatusCode.BadRequest, token.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await harness.RefreshAsync(markers["refresh"])).StatusCode);

            // The right password then signs in, so the wrong one was refused for being wrong, not for a broken page.
            await BffHarness.LoginAsync(harness.NewBrowser(), email);
            OtlpReceiver.Flush(harness.Factory.Services);
        }

        Assert.NotEqual(0, receiver.Count("logs"));
        var exported = receiver.Raw("traces") + receiver.Raw("logs");
        Assert.All(markers, marker =>
        {
            Assert.False(log.Text.Contains(marker.Value, StringComparison.Ordinal), $"The {marker.Key} marker reached the console log.");
            Assert.False(exported.Contains(marker.Value, StringComparison.Ordinal), $"The {marker.Key} marker reached the collector.");
        });
    }

    [Fact]
    public async Task A_refused_session_refresh_logs_its_code_only()
    {
        var log = new LogCapture();
        await using var harness = Harness(postgres, log);
        await harness.InitializeAsync();
        var email = $"refresh-log-{Guid.NewGuid():N}@example.com";
        await harness.SignUpAsync(email);
        await harness.ConfirmAsync(email);
        await harness.LoginAsync(email);

        // Someone else redeems the session's refresh token first, so the host's own refresh is refused when the access token expires.
        Assert.Equal(HttpStatusCode.OK, (await harness.RefreshAsBffAsync(harness.HostRefreshToken())).StatusCode);
        harness.Clock.Advance(TimeSpan.FromMinutes(20));
        await harness.Client.GetAsync("/bff/user", Ct);

        var refused = Assert.Single(log.Json(), line =>
            line.GetProperty(ErpLogFields.Message).GetString()?.StartsWith("Cookie refresh refused", StringComparison.Ordinal) == true);
        Assert.Matches(new Regex(@"^Cookie refresh refused \([a-z_.]+\)$"), refused.GetProperty(ErpLogFields.Message).GetString());
    }

    [Fact]
    public async Task A_signed_in_members_failure_carries_company_user_and_trace_id_on_every_line()
    {
        var log = new LogCapture();
        await using var harness = Harness(postgres, log);
        await harness.InitializeAsync();
        var email = $"member-log-{Guid.NewGuid():N}@example.com";
        var tenant = await harness.SignUpAsync(email);
        await harness.ConfirmAsync(email);
        await harness.LoginAsync(email);
        var userId = (await harness.UserAsync()).GetProperty("userId").GetString();
        var marker = RequestLogTests.Marker("member");
        log.Clear();

        Assert.Equal(HttpStatusCode.InternalServerError, (await harness.Client.GetAsync($"/log-test/member/throw/{marker}", Ct)).StatusCode);

        var request = Assert.Single(log.Json(ErpLogFields.RequestCategory));
        var error = Assert.Single(log.Json(), line => line.TryGetProperty(ErpLogFields.Stack, out _));
        foreach (var line in new[] { request, error })
        {
            Assert.Equal(tenant.Value.ToString(), line.GetProperty(ErpLogFields.CompanyId).GetString());
            Assert.Equal(userId, line.GetProperty(ErpLogFields.UserId).GetString());
            Assert.Equal(request.GetProperty(ErpLogFields.TraceId).GetString(), line.GetProperty(ErpLogFields.TraceId).GetString());
        }

        Assert.DoesNotContain(marker, log.Text, StringComparison.Ordinal);
    }
}
