using System.Text.Json;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Records;
using ErpCore.IntegrationTests.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// Which routes answer a member limited to some locations (GH #620): every guarded <c>/api</c> and <c>/mcp</c> endpoint says so
/// exactly once, what it says is what <see cref="LocationScopeTable"/> says, and the middleware refuses anything else.
/// </summary>
public sealed class LocationScopeRouteTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private ApiFactory _factory = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _factory = new ApiFactory(postgres, ApiFactory.EmptyPluginsDirectory());
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public void Every_api_and_mcp_endpoint_declares_its_class_exactly_once()
    {
        var guarded = Guarded("/api", "/mcp");

        Assert.Contains(guarded, endpoint => Route(endpoint).StartsWith("/mcp", StringComparison.Ordinal));
        var wrong = guarded
            .Where(endpoint => endpoint.Metadata.GetOrderedMetadata<DataScopeRule>().Count != 1)
            .Select(endpoint => $"{string.Join(",", Methods(endpoint))} {Route(endpoint)}: {endpoint.Metadata.GetOrderedMetadata<DataScopeRule>().Count}")
            .ToList();
        Assert.True(wrong.Count == 0, $"Endpoints without exactly one declaration: {string.Join("; ", wrong)}");
    }

    [Fact]
    public void The_class_of_every_route_is_the_one_in_the_table()
    {
        var expected = LocationScopeTable.Expected();
        var mapped = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var endpoint in Guarded("/api"))
        {
            var declared = string.Join("+", endpoint.Metadata.GetOrderedMetadata<DataScopeRule>().Select(rule => rule.Class));
            foreach (var method in Methods(endpoint))
            {
                mapped[$"{method} {Route(endpoint)["/api".Length..]}"] = declared;
            }
        }

        var wrong = mapped.Keys.Union(expected.Keys, StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .Select(key => (Key: key, Mapped: mapped.GetValueOrDefault(key, "(not mapped)"), Listed: expected.TryGetValue(key, out var listed) ? listed.ToString() : "(not listed)"))
            .Where(entry => entry.Mapped != entry.Listed)
            .Select(entry => $"{entry.Key}: declared {entry.Mapped}, table {entry.Listed}")
            .ToList();
        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
    }

    [Fact]
    public void The_mcp_endpoint_is_refused_to_a_limited_member()
    {
        var mcp = Guarded("/mcp");

        Assert.NotEmpty(mcp);
        Assert.All(mcp, endpoint => Assert.Equal(DataScopeClass.Refused, Assert.Single(endpoint.Metadata.GetOrderedMetadata<DataScopeRule>()).Class));
    }

    [Fact]
    public void Every_filtered_route_has_a_two_shop_check()
    {
        var filtered = Guarded("/api")
            .Where(endpoint => endpoint.Metadata.GetOrderedMetadata<DataScopeRule>().Any(rule => rule.Class == DataScopeClass.Filtered))
            .SelectMany(endpoint => Methods(endpoint).Select(method => $"{method} {Route(endpoint)["/api".Length..]}"))
            .Order(StringComparer.Ordinal);

        Assert.Equal(LocationScopeTable.Keys(LocationScopeTable.Filtered).Order(StringComparer.Ordinal), filtered);
    }

    [Fact]
    public void The_record_routes_serve_only_entities_without_location_data()
    {
        using var scope = _factory.Services.CreateScope();
        var entities = scope.ServiceProvider.GetServices<IRecordProvider>().Select(provider => provider.Entity).Order(StringComparer.Ordinal);

        // The record routes are declared NotLocationData. An entity that belongs to a warehouse must not be served there unfiltered.
        Assert.Equal(["customer", "product", "supplier"], entities);
    }

    [Theory]
    [InlineData(new DataScopeClass[0], false)]
    [InlineData(new[] { DataScopeClass.Refused }, false)]
    [InlineData(new[] { DataScopeClass.Open, DataScopeClass.Open }, false)]
    [InlineData(new[] { DataScopeClass.NotLocationData, DataScopeClass.Refused }, false)]
    [InlineData(new[] { DataScopeClass.Filtered }, true)]
    [InlineData(new[] { DataScopeClass.Open }, true)]
    [InlineData(new[] { DataScopeClass.NotLocationData }, true)]
    public async Task A_limited_member_passes_only_one_declaration_that_answers(DataScopeClass[] declared, bool passes)
    {
        var reached = false;
        var middleware = new DataScopeMiddleware(_ =>
        {
            reached = true;
            return Task.CompletedTask;
        });
        await using var services = new ServiceCollection().AddLogging().AddProblemDetails().BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Path = "/api/test-route";
        context.Response.Body = new MemoryStream();
        object[] metadata = [new AuthorizeAttribute(), .. declared.Select(item => new DataScopeRule(item))];
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(metadata), "test"));

        await middleware.InvokeAsync(context, new FixedScope(DataScope.None));

        Assert.Equal(passes, reached);
        if (!passes)
        {
            Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
            context.Response.Body.Position = 0;
            using var problem = await JsonDocument.ParseAsync(context.Response.Body, cancellationToken: Ct);
            Assert.Equal(DataScopeMiddleware.OutOfScopeCode, problem.RootElement.GetProperty("code").GetString());
        }
    }

    private static string Route(RouteEndpoint endpoint) => "/" + endpoint.RoutePattern.RawText?.TrimStart('/');

    private static IReadOnlyList<string> Methods(RouteEndpoint endpoint) =>
        endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["*"];

    private List<RouteEndpoint> Guarded(params string[] prefixes) =>
    [
        .. _factory.Services.GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(endpoint => prefixes.Any(prefix => new PathString(Route(endpoint)).StartsWithSegments(prefix)))
            .Where(endpoint => endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null
                && (endpoint.Metadata.GetMetadata<IAuthorizeData>() is not null || endpoint.Metadata.GetMetadata<AuthorizationPolicy>() is not null)),
    ];

    private sealed class FixedScope(DataScope scope) : IDataScope
    {
        public ValueTask<DataScope> GetAsync(CancellationToken cancellationToken) => ValueTask.FromResult(scope);
    }
}
