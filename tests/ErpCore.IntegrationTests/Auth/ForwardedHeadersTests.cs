using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// Who may state the client's address. Without a trusted proxy the <c>X-Forwarded-For</c> header is a claim by the caller and is
/// ignored, so every request lands in one bucket; with the proxy named, the header decides and the buckets separate.
/// </summary>
public sealed class ForwardedHeadersTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly IPAddress Proxy = IPAddress.Parse("203.0.113.10");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_a_trusted_proxy_the_forwarded_header_is_ignored()
    {
        await using var harness = await StartAsync(trustProxy: false);

        var first = await SendAsync(harness, "198.51.100.1");
        var second = await SendAsync(harness, "198.51.100.2");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
    }

    [Fact]
    public async Task With_the_proxy_trusted_the_forwarded_address_decides()
    {
        await using var harness = await StartAsync(trustProxy: true);

        var first = await SendAsync(harness, "198.51.100.1");
        var second = await SendAsync(harness, "198.51.100.2");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
    }

    /// <summary>One permit per address, so the second request of a bucket is refused and the outcome is unambiguous.</summary>
    private async Task<BffHarness> StartAsync(bool trustProxy)
    {
        var settings = new Dictionary<string, string?>
        {
            ["RateLimiting__Strict__PermitLimit"] = "1",
        };
        if (trustProxy)
        {
            settings["ForwardedHeaders__KnownProxies__0"] = Proxy.ToString();
        }

        var harness = new BffHarness(postgres, settings, services =>
            services.AddSingleton<IStartupFilter>(new RemoteAddressStartupFilter(Proxy)));
        await harness.InitializeAsync();
        return harness;
    }

    private static Task<HttpResponseMessage> SendAsync(BffHarness harness, string forwardedFor)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/Account/Login");
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        return harness.Client.SendAsync(request, Ct);
    }

    /// <summary>The test server has no remote address; it plays the reverse proxy that connects to the app.</summary>
    private sealed class RemoteAddressStartupFilter(IPAddress address) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, following) =>
            {
                context.Connection.RemoteIpAddress = address;
                await following(context);
            });
            next(app);
        };
    }
}
