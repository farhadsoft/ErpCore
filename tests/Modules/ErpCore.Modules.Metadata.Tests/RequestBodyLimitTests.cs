using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using ErpCore.Modules.Metadata.Application;
using ErpCore.Modules.Metadata.Endpoints;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ErpCore.Modules.Metadata.Tests;

/// <summary>
/// The body cap of the record routes over a real Kestrel, because the test server has no body size feature: a body over the cap is
/// refused with the same answer whether it declares its size or comes in chunks and declares none.
/// </summary>
public sealed class RequestBodyLimitTests : IAsyncLifetime
{
    private const int OverTheCap = 70_000;

    private WebApplication _app = null!;

    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton<IAuthorizationService, AllowAll>();
        builder.Services.AddScoped(_ => new RecordService(new FakeRecordStore(), null!, null!, null!, []));
        _app = builder.Build();
        _app.Use((context, next) =>
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity("test"));
            return next(context);
        });
        _app.UseAuthorization();
        _app.MapGroup("/api/metadata").MapRecords();
        await _app.StartAsync(Ct);
        var address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        _client = new HttpClient { BaseAddress = new Uri(address) };
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    [Theory]
    [InlineData("POST", "/api/metadata/records/memo", true)]
    [InlineData("POST", "/api/metadata/records/memo", false)]
    [InlineData("PUT", "/api/metadata/records/memo/0195f000-0000-7000-8000-000000000001", true)]
    [InlineData("PUT", "/api/metadata/records/memo/0195f000-0000-7000-8000-000000000001", false)]
    public async Task A_body_over_the_cap_is_refused_with_or_without_a_declared_size(string method, string path, bool chunked)
    {
        Assert.Equal("metadata.limit_exceeded", await CodeAsync(method, path, OverTheCap, chunked));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_body_under_the_cap_reaches_the_route(bool chunked)
    {
        Assert.Equal("metadata.record_data_required", await CodeAsync("POST", "/api/metadata/records/memo", 100, chunked));
    }

    private async Task<string?> CodeAsync(string method, string path, int padding, bool chunked)
    {
        var body = Encoding.UTF8.GetBytes($$"""{"version":1,"data":null,"padding":"{{new string('x', padding)}}"}""");
        using var request = new HttpRequestMessage(new HttpMethod(method), path) { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new("application/json");
        request.Headers.TransferEncodingChunked = chunked;
        using var response = await _client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString();
    }

    private sealed class AllowAll : IAuthorizationService
    {
        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object? resource, IEnumerable<IAuthorizationRequirement> requirements) =>
            Task.FromResult(AuthorizationResult.Success());

        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object? resource, string policyName) =>
            Task.FromResult(AuthorizationResult.Success());
    }
}
