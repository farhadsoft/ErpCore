using System.Net;
using ErpCore.Api.Hosting;
using ErpCore.IntegrationTests.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// The browser hardening every answer carries: <c>X-Content-Type-Options: nosniff</c>, so a file is never run as a type it
/// was not served as, and <c>Content-Security-Policy: frame-ancestors 'none'</c>, so no other site can frame a page of ours. Every
/// answer counts, including those made before any page runs (the antiforgery 400, the rate-limit 429). <c>Strict-Transport-Security</c>
/// is sent only where it cannot lock anyone out by accident: Production, over HTTPS the host can trust, to a host name that is not
/// loopback, and only while it is enabled. The production 500 is covered in <see cref="Api.ProblemDetailsTests"/>.
/// </summary>
public sealed class SecurityHeadersTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string SpaMarker = "erpcore-spa-shell";

    private const string Csp = "frame-ancestors 'none'";

    private const string OneYear = "max-age=31536000";

    private const string PublicHost = "erp.example.test";

    private static readonly string Query = $"?userId={Guid.NewGuid()}&membershipId={Guid.NewGuid()}&code=made-up-token";

    private static readonly IPAddress Proxy = IPAddress.Parse("203.0.113.10");

    private static readonly IPAddress Stranger = IPAddress.Parse("198.51.100.7");

    private string _spaDirectory = string.Empty;
    private PhysicalFileProvider _spaFiles = null!;
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _spaDirectory = Path.Combine(Path.GetTempPath(), $"erpcore-spa-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_spaDirectory);
        await File.WriteAllTextAsync(Path.Combine(_spaDirectory, "index.html"), $"<!doctype html><title>{SpaMarker}</title>", Ct);
        await File.WriteAllTextAsync(Path.Combine(_spaDirectory, "app.js"), "console.log('erpcore');", Ct);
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
    [InlineData("/api/identity/me/tenants", HttpStatusCode.Unauthorized)]
    [InlineData("/api/nothing", HttpStatusCode.NotFound)]
    [InlineData("/Account/ResetPassword", HttpStatusCode.OK)]
    [InlineData("/", HttpStatusCode.OK)]
    [InlineData("/customers", HttpStatusCode.OK)]
    [InlineData("/app.js", HttpStatusCode.OK)]
    public async Task Every_answer_forbids_sniffing_and_framing(string path, HttpStatusCode status)
    {
        var response = await _harness.NewBrowser().GetAsync(path.StartsWith("/Account/", StringComparison.Ordinal) ? path + Query : path, Ct);

        Assert.Equal(status, response.StatusCode);
        if (path is "/" or "/customers")
        {
            // The control: this is the SPA shell from the test folder, not some other 200.
            Assert.Contains(SpaMarker, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        AssertHardened(response);

        // Development is never told to remember HTTPS.
        Assert.False(response.Headers.Contains("Strict-Transport-Security"), "Development sent HSTS");
    }

    [Fact]
    public async Task A_post_without_the_antiforgery_token_is_refused_and_still_hardened()
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["NewPassword"] = BffHarness.Password });
        var response = await _harness.NewBrowser().PostAsync("/Account/ResetPassword" + Query, form, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertHardened(response);
    }

    [Fact]
    public async Task A_rate_limited_request_is_still_hardened()
    {
        // One permit per address, so the second request is the one the limiter answers before any page runs.
        await using var harness = new BffHarness(postgres, new Dictionary<string, string?> { ["RateLimiting__Strict__PermitLimit"] = "1" });
        await harness.InitializeAsync();

        var first = await harness.Client.GetAsync("/Account/ResetPassword" + Query, Ct);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var limited = await harness.Client.GetAsync("/Account/ResetPassword" + Query, Ct);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        AssertHardened(limited);
    }

    [Fact]
    public async Task Production_sends_HSTS_only_over_trusted_HTTPS_to_a_public_host()
    {
        using var certificates = new IdentityCertificates();
        await using var factory = Production(certificates, new() { ["ForwardedHeaders__KnownProxies__0"] = Proxy.ToString() });
        using var client = factory.CreateClient();

        // Present: the trusted proxy terminated TLS, and a direct HTTPS connection.
        Assert.Equal([OneYear], Hsts(await SendAsync(client, $"http://{PublicHost}/api/nothing", Proxy, forwardedProto: "https")));
        Assert.Equal([OneYear], Hsts(await SendAsync(client, $"https://{PublicHost}/api/nothing")));

        // Absent: plain HTTP, and an HTTPS claim by a caller the host does not trust.
        Assert.Empty(Hsts(await SendAsync(client, $"http://{PublicHost}/api/nothing")));
        Assert.Empty(Hsts(await SendAsync(client, $"http://{PublicHost}/api/nothing", Stranger, forwardedProto: "https")));

        // Absent: a loopback name, which would pin HTTPS on every local service of the machine.
        foreach (var loopback in new[] { "localhost", "127.0.0.1", "[::1]", "LOCALHOST" })
        {
            Assert.Empty(Hsts(await SendAsync(client, $"https://{loopback}/api/nothing")));
        }
    }

    [Fact]
    public async Task Production_with_HSTS_switched_off_sends_none()
    {
        using var certificates = new IdentityCertificates();
        await using var factory = Production(certificates, new() { ["SecurityHeaders__Hsts__Enabled"] = "false" });
        using var client = factory.CreateClient();

        var response = await SendAsync(client, $"https://{PublicHost}/api/nothing");

        AssertHardened(response);
        Assert.Empty(Hsts(response));
    }

    [Fact]
    public async Task A_max_age_of_zero_is_sent_so_browsers_forget_the_pin()
    {
        using var certificates = new IdentityCertificates();
        await using var factory = Production(certificates, new() { ["SecurityHeaders__Hsts__MaxAgeSeconds"] = "0" });
        using var client = factory.CreateClient();

        Assert.Equal(["max-age=0"], Hsts(await SendAsync(client, $"https://{PublicHost}/api/nothing")));
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Staging")]
    public async Task No_environment_but_Production_sends_HSTS(string environment)
    {
        using var certificates = new IdentityCertificates();
        await using var factory = Host(environment, certificates, new() { ["ForwardedHeaders__KnownProxies__0"] = Proxy.ToString() });
        using var client = factory.CreateClient();

        // Every condition but the environment holds: trusted HTTPS, a public host, HSTS enabled.
        var response = await SendAsync(client, $"https://{PublicHost}/api/nothing");

        AssertHardened(response);
        Assert.Empty(Hsts(response));
    }

    [Fact]
    public async Task A_negative_max_age_is_refused()
    {
        // The host logs and swallows a startup failure, so the check is made on the options the host registers.
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["SecurityHeaders:Hsts:MaxAgeSeconds"] = "-1" })
            .Build();
        var services = new ServiceCollection();
        services.AddHostSecurityHeaders(configuration);
        await using var provider = services.BuildServiceProvider();

        var validation = Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptions<SecurityHeadersOptions>>().Value);

        Assert.Contains("SecurityHeaders:Hsts:MaxAgeSeconds", validation.Message, StringComparison.Ordinal);
    }

    private WebApplicationFactory<Program> Production(IdentityCertificates certificates, Dictionary<string, string?> settings) =>
        Host("Production", certificates, settings);

    private WebApplicationFactory<Program> Host(string environment, IdentityCertificates certificates, Dictionary<string, string?> settings) =>
        new ApiFactory(postgres, ApiFactory.EmptyPluginsDirectory(), environment, certificates, environmentVariables: settings)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.AddSingleton<IStartupFilter, TestConnectionStartupFilter>()));

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, string url, IPAddress? from = null, string? forwardedProto = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (from is not null)
        {
            request.Headers.Add(TestConnectionStartupFilter.RemoteAddressHeader, from.ToString());
        }

        if (forwardedProto is not null)
        {
            request.Headers.Add("X-Forwarded-Proto", forwardedProto);
        }

        return client.SendAsync(request, Ct);
    }

    private static string[] Hsts(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Strict-Transport-Security", out var values) ? [.. values] : [];

    private static void AssertHardened(HttpResponseMessage response)
    {
        Assert.Equal(["nosniff"], response.Headers.TryGetValues("X-Content-Type-Options", out var sniff) ? sniff : []);
        Assert.Equal([Csp], response.Headers.TryGetValues("Content-Security-Policy", out var csp) ? csp : []);
    }

    /// <summary>
    /// The test server has no remote address; a test names the one the request comes from, as a reverse proxy's connection would.
    /// The scheme and host come from the request URL itself.
    /// </summary>
    private sealed class TestConnectionStartupFilter : IStartupFilter
    {
        public const string RemoteAddressHeader = "X-Test-Remote-Address";

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, following) =>
            {
                if (context.Request.Headers.TryGetValue(RemoteAddressHeader, out var address))
                {
                    context.Connection.RemoteIpAddress = IPAddress.Parse(address.ToString());
                }

                await following(context);
            });
            next(app);
        };
    }
}
