using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;

namespace ErpCore.IntegrationTests.Api;

/// <summary>
/// Every error the API produces is RFC 7807 Problem Details (docs/conventions/code.md): an entity that does not exist, a route that
/// does not exist, and an exception nobody handled. The SPA files come from a folder that holds an <c>index.html</c>, so a route that
/// wrongly falls through to the SPA shows up as a 200 page instead of an empty 404.
/// </summary>
public sealed class ProblemDetailsTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string SpaMarker = "erpcore-spa-shell";
    private const string FailureMarker = "disk-failure-marker-7f3a";

    private string _spaDirectory = string.Empty;
    private PhysicalFileProvider _spaFiles = null!;
    private WebApplicationFactory<Program> _factory = null!;

    public async ValueTask InitializeAsync()
    {
        _spaDirectory = Path.Combine(Path.GetTempPath(), $"erpcore-spa-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_spaDirectory);
        await File.WriteAllTextAsync(Path.Combine(_spaDirectory, "index.html"), $"<!doctype html><title>{SpaMarker}</title>", TestContext.Current.CancellationToken);

        // The host has no wwwroot in the repository, so the static file middleware is pointed at the folder instead.
        _spaFiles = new PhysicalFileProvider(_spaDirectory);
        _factory = new ApiFactory(postgres, ApiFactory.EmptyPluginsDirectory())
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.Configure<StaticFileOptions>(options => options.FileProvider = _spaFiles);
                services.Configure<DefaultFilesOptions>(options => options.FileProvider = _spaFiles);
            }));
    }

    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
        _spaFiles.Dispose();
        Directory.Delete(_spaDirectory, recursive: true);
    }

    [Fact]
    public async Task An_entity_asked_anonymously_is_a_401_problem()
    {
        // The definition needs a member with metadata.definitions.read; the 404 for an unknown name is covered with a signed-in member
        // in HostTests.
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/metadata/entities/doesNotExist", TestContext.Current.CancellationToken);

        AssertProblem(response, await ReadAsync(response), HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("/api")]
    [InlineData("/api/nothing")]
    [InlineData("/api/metadata/nothing/deeper")]
    public async Task An_unknown_api_route_is_a_404_problem_and_not_the_spa_shell(string path)
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        var body = await ReadAsync(response);
        AssertProblem(response, body, HttpStatusCode.NotFound);
        Assert.DoesNotContain(SpaMarker, body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/customers")]
    public async Task The_spa_shell_still_answers_client_routes(string path)
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains(SpaMarker, await ReadAsync(response), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Development", true)]
    [InlineData("Production", false)]
    public async Task An_unhandled_exception_shows_its_detail_only_in_Development(string environment, bool showsDetail)
    {
        // The SPA fallback reads index.html through the static file provider, so a failing disk makes the request throw.
        using var certificates = new IdentityCertificates();
        await using var factory = new ApiFactory(postgres, ApiFactory.EmptyPluginsDirectory(), environment, certificates)
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
                services.Configure<StaticFileOptions>(options => options.FileProvider = new FailingFileProvider())));
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/customers", TestContext.Current.CancellationToken);

        var body = await ReadAsync(response);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        if (showsDetail)
        {
            // The control: the failure does surface its message, so its absence below is the handler's doing.
            Assert.Contains(FailureMarker, body, StringComparison.Ordinal);
            return;
        }

        AssertProblem(response, body, HttpStatusCode.InternalServerError);
        Assert.DoesNotContain(FailureMarker, body, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(IOException), body, StringComparison.Ordinal);
        Assert.DoesNotContain("   at ", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_production_500_problem_sends_no_referrer_although_the_handler_clears_the_headers()
    {
        // The exception handler clears the response before it writes its problem, so a header set on the way in is lost.
        // A probe header set eagerly at the very front of the pipeline is the control: its absence proves the clear ran, so the
        // Referrer-Policy that is still there was not merely left over.
        using var certificates = new IdentityCertificates();
        await using var factory = new ApiFactory(postgres, ApiFactory.EmptyPluginsDirectory(), "Production", certificates)
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.Configure<StaticFileOptions>(options => options.FileProvider = new FailingFileProvider());
                services.AddSingleton<IStartupFilter, EagerProbeHeader>();
            }));
        using var client = factory.CreateClient();

        // Positive control: on an answer the handler does not touch, the probe is there, so its absence on the 500 means something.
        var untouched = await client.GetAsync("/api/nothing", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, untouched.StatusCode);
        Assert.Equal(["set-eagerly"], untouched.Headers.TryGetValues(EagerProbeHeader.Name, out var probeValues) ? probeValues : []);

        var response = await client.GetAsync("/customers", TestContext.Current.CancellationToken);

        AssertProblem(response, await ReadAsync(response), HttpStatusCode.InternalServerError);
        Assert.False(response.Headers.Contains(EagerProbeHeader.Name), "the probe survived, so the handler did not clear the headers");
        Assert.Equal(["no-referrer"], response.Headers.TryGetValues("Referrer-Policy", out var values) ? values : []);
    }

    [Fact]
    public async Task The_production_500_problem_forbids_sniffing_and_framing_although_the_handler_clears_the_headers()
    {
        // As above, now for the browser hardening: the probe proves the clear ran, so the headers that are
        // still there were set while the response started, not left over.
        using var certificates = new IdentityCertificates();
        await using var factory = new ApiFactory(postgres, ApiFactory.EmptyPluginsDirectory(), "Production", certificates)
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.Configure<StaticFileOptions>(options => options.FileProvider = new FailingFileProvider());
                services.AddSingleton<IStartupFilter, EagerProbeHeader>();
            }));
        using var client = factory.CreateClient();

        var untouched = await client.GetAsync("/api/nothing", TestContext.Current.CancellationToken);
        Assert.Equal(["set-eagerly"], untouched.Headers.TryGetValues(EagerProbeHeader.Name, out var probeValues) ? probeValues : []);

        var response = await client.GetAsync("/customers", TestContext.Current.CancellationToken);

        AssertProblem(response, await ReadAsync(response), HttpStatusCode.InternalServerError);
        Assert.False(response.Headers.Contains(EagerProbeHeader.Name), "the probe survived, so the handler did not clear the headers");
        Assert.Equal(["nosniff"], response.Headers.TryGetValues("X-Content-Type-Options", out var sniff) ? sniff : []);
        Assert.Equal(["frame-ancestors 'none'"], response.Headers.TryGetValues("Content-Security-Policy", out var csp) ? csp : []);
    }

    private static Task<string> ReadAsync(HttpResponseMessage response) =>
        response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

    private static void AssertProblem(HttpResponseMessage response, string body, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var problem = JsonDocument.Parse(body);
        Assert.Equal((int)status, problem.RootElement.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(problem.RootElement.GetProperty("title").GetString()));
    }

    /// <summary>Sets a header before anything else runs, as a header set on the way in would be.</summary>
    private sealed class EagerProbeHeader : IStartupFilter
    {
        public const string Name = "X-Probe";

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Response.Headers[Name] = "set-eagerly";
                return nextMiddleware(context);
            });
            next(app);
        };
    }

    private sealed class FailingFileProvider : IFileProvider
    {
        public IFileInfo GetFileInfo(string subpath) => throw new IOException(FailureMarker);

        public IDirectoryContents GetDirectoryContents(string subpath) => throw new IOException(FailureMarker);

        public IChangeToken Watch(string filter) => NullChangeToken.Singleton;
    }
}
