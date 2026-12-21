using System.Net;
using ErpCore.Api.Bff;
using ErpCore.Infrastructure.Authorization;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// The server setup: the public address is https, the host calls itself on a plain-http address of its own (compose's
/// <c>http://localhost:8080</c>). Every call the sign-in makes to the token server, the key set included, must reach that internal
/// address as http; an https call to the plain-http port is what a real network refuses.
/// </summary>
public sealed class BackchannelAddressTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Internal = "http://localhost:8080";

    private readonly List<Uri> _calls = [];

    private BffHarness _harness = null!;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(
            postgres,
            new Dictionary<string, string?> { ["Identity__Bff__BackchannelBaseUrl"] = Internal },
            services => services.Configure<OpenIdConnectOptions>(AuthSchemes.BffOidc, options =>
                options.BackchannelHttpHandler = new BackchannelRewriteHandler(new Uri(BffHarness.PublicOrigin), new Uri(Internal))
                {
                    InnerHandler = new InternalOnlyHandler(() => _harness.Factory.Server.CreateHandler(), _calls),
                }));
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_sign_in_reaches_the_token_server_only_on_its_internal_address()
    {
        var email = $"backchannel-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);

        var failed = await Record.ExceptionAsync(() => _harness.LoginAsync(email));

        lock (_calls)
        {
            Assert.NotEmpty(_calls);
            Assert.All(_calls, call => Assert.Equal(Internal, call.GetLeftPart(UriPartial.Authority)));
        }

        Assert.Null(failed);
        Assert.Equal(HttpStatusCode.OK, (await _harness.Client.GetAsync("/bff/user", TestContext.Current.CancellationToken)).StatusCode);
    }

    /// <summary>The test server, behind a check that refuses what the real port would: anything but plain http to the internal address.</summary>
    private sealed class InternalOnlyHandler(Func<HttpMessageHandler> resolve, List<Uri> calls) : HttpMessageHandler
    {
        private HttpMessageInvoker? _inner;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            var uri = request.RequestUri!;
            lock (calls)
            {
                calls.Add(uri);
            }

            if (uri.GetLeftPart(UriPartial.Authority) != Internal)
            {
                throw new HttpRequestException($"{uri} is not the internal address.");
            }

            _inner ??= new HttpMessageInvoker(resolve());
            return _inner.SendAsync(request, cancellationToken);
        }
    }
}
