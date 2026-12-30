using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// The account links carry their token in the query string, so the browser must be told never to send it on in a <c>Referer</c> header.
/// Every answer counts, not only the page's own: the antiforgery 400 and the rate-limit 429 are made before any page code runs.
/// The production 500 is covered in <see cref="Api.ProblemDetailsTests"/>, which owns the failing file provider.
/// </summary>
public sealed class ReferrerPolicyTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string SpaMarker = "erpcore-spa-shell";

    // Made-up but well-formed link parameters: the header must not depend on the token being valid.
    private static readonly string Query = $"?userId={Guid.NewGuid()}&membershipId={Guid.NewGuid()}&code=made-up-token";

    private string _spaDirectory = string.Empty;
    private PhysicalFileProvider _spaFiles = null!;
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _spaDirectory = Path.Combine(Path.GetTempPath(), $"erpcore-spa-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_spaDirectory);
        await File.WriteAllTextAsync(Path.Combine(_spaDirectory, "index.html"), $"<!doctype html><title>{SpaMarker}</title>", Ct);
        _spaFiles = new PhysicalFileProvider(_spaDirectory);

        _harness = new BffHarness(postgres, configureServices: services =>
        {
            services.Configure<StaticFileOptions>(options => options.FileProvider = _spaFiles);
            services.Configure<DefaultFilesOptions>(options => options.FileProvider = _spaFiles);
        });
        await _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _harness.DisposeAsync();
        _spaFiles.Dispose();
        Directory.Delete(_spaDirectory, recursive: true);
    }

    [Theory]
    [InlineData("/Account/AcceptInvitation")]
    [InlineData("/Account/ResetPassword")]
    [InlineData("/Account/ConfirmEmail")]
    public async Task A_link_page_sends_no_referrer(string page)
    {
        var response = await _harness.NewBrowser().GetAsync(page + Query, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertNoReferrer(response);
    }

    [Theory]
    [InlineData("/Account/AcceptInvitation")]
    [InlineData("/Account/ResetPassword")]
    [InlineData("/Account/ConfirmEmail")]
    public async Task A_post_without_the_antiforgery_token_is_refused_and_still_sends_no_referrer(string page)
    {
        // A fresh browser has neither the antiforgery cookie nor the form field: the antiforgery filter answers before the page does.
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["NewPassword"] = BffHarness.Password,
        });
        var response = await _harness.NewBrowser().PostAsync(page + Query, form, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertNoReferrer(response);
    }

    [Theory]
    [InlineData("/Account/AcceptInvitation")]
    [InlineData("/Account/ResetPassword")]
    public async Task A_rate_limited_request_still_sends_no_referrer(string page)
    {
        // The rate limiter answers before the endpoint runs. One permit per address, so the second request is the limited one.
        await using var harness = new BffHarness(postgres, new Dictionary<string, string?>
        {
            ["RateLimiting__Strict__PermitLimit"] = "1",
        });
        await harness.InitializeAsync();

        var first = await harness.Client.GetAsync(page + Query, Ct);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        AssertNoReferrer(first);

        var limited = await harness.Client.GetAsync(page + Query, Ct);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        AssertNoReferrer(limited);
    }

    [Theory]
    [InlineData("/api/identity/me/tenants", HttpStatusCode.Unauthorized)]
    [InlineData("/api/nothing", HttpStatusCode.NotFound)]
    [InlineData("/", HttpStatusCode.OK)]
    [InlineData("/customers", HttpStatusCode.OK)]
    public async Task Api_answers_and_the_spa_send_no_referrer(string path, HttpStatusCode status)
    {
        var response = await _harness.NewBrowser().GetAsync(path, Ct);

        Assert.Equal(status, response.StatusCode);
        if (status == HttpStatusCode.OK)
        {
            // The control: this is the SPA shell from the test folder, not some other 200.
            Assert.Contains(SpaMarker, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        AssertNoReferrer(response);
    }

    private static void AssertNoReferrer(HttpResponseMessage response) =>
        Assert.Equal(["no-referrer"], response.Headers.TryGetValues("Referrer-Policy", out var values) ? values : []);
}
