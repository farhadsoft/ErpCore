using System.Net;
using System.Text;
using System.Text.Json;
using ErpCore.Api.Bff;
using ErpCore.Api.Demo;
using ErpCore.Infrastructure;
using ErpCore.Infrastructure.Configuration;
using ErpCore.Infrastructure.Hosting;
using ErpCore.IntegrationTests.Api;
using ErpCore.Modules.Identity;
using ErpCore.Modules.Identity.Infrastructure;
using JasperFx;
using Wolverine;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Options;
using OpenIddict.Server;

namespace ErpCore.IntegrationTests.Host;

public sealed class HostTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private ApiFactory _factory = null!;

    public ValueTask InitializeAsync()
    {
        _factory = new ApiFactory(postgres, ApiFactory.EmptyPluginsDirectory());
        return ValueTask.CompletedTask;
    }

    [Fact]
    public void The_host_runs_against_the_fixture_database()
    {
        // Proves the environment variables above reached the host's configuration: without them row-level security
        // would filter everything and /health's Npgsql check would fail.
        Assert.Equal(postgres.AppConnectionString, _factory.Services.GetRequiredService<IConfiguration>()["ConnectionStrings:erpcore"]);
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Health_is_reported()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/health", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal("Healthy", document.RootElement.GetProperty("status").GetString());
        var deadLetters = document.RootElement.GetProperty("checks").EnumerateArray()
            .Single(check => check.GetProperty("name").GetString() == "dead_letters");
        Assert.Equal(0, deadLetters.GetProperty("data").GetProperty("count").GetInt64());
    }

    [Fact]
    public async Task The_build_endpoint_names_the_running_build_and_nothing_else()
    {
        // The SPA compares this id with the one baked into its bundle, so the contract is exact: anonymous, one "id"
        // property, no versions, host name or environment leaking beside it.
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/build", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var properties = document.RootElement.EnumerateObject().ToList();
        var only = Assert.Single(properties);
        Assert.Equal("id", only.Name);
        Assert.Equal(AppBuild.Id, only.Value.GetString());
    }

    [Fact]
    public async Task Startup_fails_outside_Development_without_OpenIddict_certificates()
    {
        await using var factory = new ApiFactory(postgres, ApiFactory.EmptyPluginsDirectory(), "Production");

        // WebApplicationFactory surfaces the host's startup failure as a disposed provider, so the message is asserted
        // against the same options registration the host validates on start.
        Assert.NotNull(Record.Exception(() => factory.CreateClient()));

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:erpcore"] = "Host=localhost;Database=unused",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { EnvironmentName = "Production" });
        new IdentityModule().Register(services, configuration);
        await using var provider = services.BuildServiceProvider();

        var validation = Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptionsMonitor<OpenIddictServerOptions>>().Get(Options.DefaultName));

        Assert.Contains("Identity:SigningCertificate:Path", validation.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Startup_fails_outside_Development_without_the_data_protection_certificate()
    {
        // GH #7: outside Development the key ring is never stored in plaintext, so a host without the certificate does not start.
        using var certificates = new IdentityCertificates();
        await using var factory = new ApiFactory(
            postgres,
            ApiFactory.EmptyPluginsDirectory(),
            "Production",
            certificates,
            environmentVariables: new Dictionary<string, string?>
            {
                ["DataProtection__Certificate__Path"] = null,
                ["DataProtection__Certificate__Password"] = null,
            });

        Assert.NotNull(Record.Exception(() => factory.CreateClient()));

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:erpcore"] = "Host=localhost;Database=unused",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { EnvironmentName = "Production" });
        new IdentityModule().Register(services, configuration);
        await using var provider = services.BuildServiceProvider();

        var validation = Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IOptionsMonitor<DataProtectionCertificateOptions>>().Get(Options.DefaultName));

        Assert.Equal(
            "DataProtection:Certificate:Path is required outside Development — see docs/self-hosting.md#data-protection-keys",
            Assert.Single(validation.Failures));
    }

    [Fact]
    public async Task Codegen_write_builds_the_service_graph_outside_Development_without_production_configuration()
    {
        // The Dockerfile runs `codegen write` as Production with placeholder settings and no secrets, and never starts the host.
        // An eager configuration check in Program or a module Register method breaks the image build, so this test builds the real
        // graph with the Dockerfile's settings and then resolves what the command resolves.
        await using var factory = new ApiFactory(
            postgres,
            ApiFactory.EmptyPluginsDirectory(),
            "Production",
            startHost: false,
            environmentVariables: new Dictionary<string, string?>
            {
                ["ConnectionStrings__erpcore"] = "Host=codegen;Database=codegen",
                ["ConnectionStrings__erpcore_migrations"] = "Host=codegen;Database=codegen",
                // Not set in the Dockerfile either: a production host refuses to start without them, and codegen never starts.
                ["Identity__Bff__ClientSecret"] = null,
                ["Email__Smtp__Host"] = null,
                ["Email__From"] = null,
            });

        // Touch Services first: the factory builds the host lazily, and this is where an eager configuration check throws.
        _ = factory.Services;
        try
        {
            var exitCode = await factory.Host.RunJasperFxCommands(["codegen", "write"]);
            Assert.Equal(0, exitCode);
        }
        finally
        {
            // The command sets a process-wide flag that Wolverine reads to run every later host in mediator-only mode. Leaving it
            // set breaks the next host in this test process (the first request that uses the outbox returns 500).
            JasperFx.CodeGeneration.DynamicCodeBuilder.WithinCodegenCommand = false;
        }

        Assert.False(JasperFx.CodeGeneration.DynamicCodeBuilder.WithinCodegenCommand);
    }

    [Fact]
    public async Task Startup_fails_outside_Development_without_the_bff_client_secret()
    {
        using var certificates = new IdentityCertificates();
        await using var factory = new ApiFactory(
            postgres,
            ApiFactory.EmptyPluginsDirectory(),
            "Production",
            certificates,
            environmentVariables: new Dictionary<string, string?> { ["Identity__Bff__ClientSecret"] = null });

        // Starting the host runs the startup validators: the missing secret stops it there, not while the graph is built.
        Assert.NotNull(Record.Exception(() => factory.CreateClient()));

        var environment = new HostingEnvironment { EnvironmentName = "Production" };
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:erpcore"] = "Host=localhost;Database=unused",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(environment);
        services.AddBffSession(configuration, environment);
        await using var provider = services.BuildServiceProvider();

        var validation = Assert.Throws<OptionsValidationException>(() =>
            provider.GetRequiredService<IStartupValidator>().Validate());

        Assert.Contains(
            $"{BffClientSecret.ConfigurationKey} is required outside Development.",
            validation.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Liveness_is_reported()
    {
        using var client = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/alive", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task Health_never_writes_a_check_description_or_exception()
    {
        // /health and /alive are anonymous (EndpointAuthorizationTests pins that), and a real check can put host or connection
        // details in its description, exception and data — the Npgsql one does. This forces the postgres check to fail with a
        // secret-bearing result and proves none of it reaches either body.
        await using var factory = new ApiFactory(postgres, ApiFactory.EmptyPluginsDirectory())
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.Configure<HealthCheckServiceOptions>(options =>
            {
                var pg = options.Registrations.Single(r => r.Name == "postgres");
                options.Registrations.Remove(pg);
                options.Registrations.Add(new HealthCheckRegistration("postgres", _ => new FailingCheck(), HealthStatus.Unhealthy, ["ready"]));
            })));

        using var client = factory.CreateClient();

        var healthResponse = await client.GetAsync("/health", TestContext.Current.CancellationToken);
        var healthBody = await healthResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var aliveResponse = await client.GetAsync("/alive", TestContext.Current.CancellationToken);
        var aliveBody = await aliveResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.DoesNotContain("SECRET-HOST", healthBody, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET-HOST", aliveBody, StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, healthResponse.StatusCode);
        using var document = JsonDocument.Parse(healthBody);
        Assert.Equal("Unhealthy", document.RootElement.GetProperty("status").GetString());
        var postgresEntry = document.RootElement.GetProperty("checks").EnumerateArray()
            .Single(check => check.GetProperty("name").GetString() == "postgres");
        Assert.Equal("Unhealthy", postgresEntry.GetProperty("status").GetString());
        Assert.Equal(["name", "status"], postgresEntry.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.DoesNotContain(document.RootElement.GetProperty("checks").EnumerateArray(), check => check.TryGetProperty("description", out _));

        // /alive runs only the liveness checks and now answers through the same writer: redacted JSON, overall status Healthy.
        Assert.Equal(HttpStatusCode.OK, aliveResponse.StatusCode);
        using var aliveDocument = JsonDocument.Parse(aliveBody);
        Assert.Equal("Healthy", aliveDocument.RootElement.GetProperty("status").GetString());
    }

    /// <summary>A check whose description, exception and data all name a host that must never appear in a public body.</summary>
    private sealed class FailingCheck : IHealthCheck
    {
        public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
            Task.FromResult(HealthCheckResult.Unhealthy(
                "connect to SECRET-HOST-10.0.0.1 failed",
                new InvalidOperationException("Host=SECRET-HOST-10.0.0.1;Password=x"),
                new Dictionary<string, object> { ["host"] = "SECRET-HOST-10.0.0.1" }));
    }

    [Fact]
    public async Task Entity_definitions_are_served_to_a_member_who_may_read_them()
    {
        // The endpoint needs a signed-in member with metadata.definitions.read (the Admin role holds every permission).
        await using var harness = new Auth.BffHarness(postgres);
        await harness.InitializeAsync();
        var email = $"host-{Guid.NewGuid():N}@example.com";
        await harness.SignUpAsync(email);
        await harness.ConfirmAsync(email);
        await harness.LoginAsync(email);

        Assert.Equal(HttpStatusCode.OK, (await harness.Client.GetAsync("/api/metadata/entities/customer", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await harness.Client.GetAsync("/api/metadata/entities/doesNotExist", TestContext.Current.CancellationToken)).StatusCode);

        // Anonymous: the endpoint is not open any more.
        using var anonymous = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/metadata/entities/customer", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task The_mcp_endpoint_refuses_a_caller_without_a_bearer_token()
    {
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"tests","version":"1.0"}}}""",
                Encoding.UTF8,
                "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        // A session cookie is not enough either: the endpoint asks for the bearer scheme on purpose (McpTests exercises the token).
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task The_openapi_document_needs_a_token_outside_development()
    {
        using var certificates = new IdentityCertificates();
        await using var factory = new ApiFactory(postgres, ApiFactory.EmptyPluginsDirectory(), "Production", certificates);
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task The_openapi_document_is_published()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.StartsWith("3.", document.RootElement.GetProperty("openapi").GetString(), StringComparison.Ordinal);
        Assert.Contains("/api/metadata/entities/{name}", document.RootElement.GetProperty("paths").EnumerateObject().Select(p => p.Name));

        // A route whose body may be missing still describes that body.
        var post = document.RootElement.GetProperty("paths").GetProperty("/api/sales/invoices/{id}/post").GetProperty("post");
        Assert.True(post.TryGetProperty("requestBody", out var body), post.GetRawText());
        Assert.True(body.GetProperty("content").TryGetProperty("application/json", out _), body.GetRawText());
    }

    [Fact]
    public void Wolverine_loads_the_pre_built_handlers_from_the_host_assembly()
    {
        // `codegen write` in the Docker build writes the handlers into ErpCore.Api (Internal/Generated), and TypeLoadMode.Static reads
        // them from ApplicationAssembly. Unset, Wolverine picks the assembly that called UseWolverine -- ErpCore.Infrastructure -- and
        // the published image refuses to start.
        var options = _factory.Services.GetRequiredService<WolverineOptions>();

        Assert.Same(typeof(Program).Assembly, options.ApplicationAssembly);
    }

    [Fact]
    public void Demo_seed_is_refused_outside_Development()
    {
        // The seed signs a user up with a published password, so a production host must not start with it on.
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [DemoSeed.ConfigurationKey] = "true" })
            .Build();
        var services = new ServiceCollection();

        var refused = Assert.Throws<ConfigurationErrorException>(() =>
            services.AddDemoSeed(configuration, new HostingEnvironment { EnvironmentName = "Production" }));

        Assert.Contains(DemoSeed.ConfigurationKey, refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(services, descriptor => descriptor.ImplementationType == typeof(DemoSeeder));
    }

    [Fact]
    public void Demo_seed_registers_its_seeder_only_when_it_is_enabled_in_Development()
    {
        var development = new HostingEnvironment { EnvironmentName = "Development" };
        var enabled = new ServiceCollection();
        enabled.AddLogging();
        enabled.AddDemoSeed(
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [DemoSeed.ConfigurationKey] = "true" }).Build(),
            development);

        Assert.Contains(enabled, descriptor => descriptor.ImplementationType == typeof(DemoSeeder));

        // Absent configuration is the default: a Development host with no Demo:Seed starts empty and seeds nothing.
        var absent = new ServiceCollection();
        absent.AddLogging();
        absent.AddDemoSeed(new ConfigurationBuilder().Build(), development);

        Assert.DoesNotContain(absent, descriptor => descriptor.ImplementationType == typeof(DemoSeeder));
    }
}
