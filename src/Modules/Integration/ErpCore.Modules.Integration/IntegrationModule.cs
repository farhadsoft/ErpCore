using ErpCore.Infrastructure;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Modules;
using ErpCore.Modules.Integration.Mcp;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Integration.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ErpCore.Modules.Integration;

/// <summary>Owns the automatic HTTP surface: the OpenAPI document and the MCP server.</summary>
public sealed class IntegrationModule : IModule
{
    public string Name => "Integration";

    public void Register(IServiceCollection services, IConfiguration config)
    {
        services.AddModuleDbContext<IntegrationDbContext>(config);

        services.AddOpenApi();
        services.AddMcpServer().WithHttpTransport().WithTools<TenantTools>();
    }

    public void MapEndpoints(IEndpointRouteBuilder app)
    {
        // The schema of the API itself is open in Development and needs a token everywhere else.
        var openApi = app.MapOpenApi();
        openApi.ScopeNotLocationData("the schema of the API, no company data");
        var environment = app.ServiceProvider.GetRequiredService<IHostEnvironment>();
        if (!environment.IsDevelopment())
        {
            openApi.RequireAuthorization();
        }

        // A bearer token only: a browser session would let a page drive the tools, which the antiforgery rule cannot see here.
        app.MapMcp("/mcp").RequireAuthorization(
            new AuthorizeAttribute { AuthenticationSchemes = AuthSchemes.Bearer })
            .ScopeRefused();

        // The build the server is running, so a tab notices an upgrade under it. Anonymous on purpose: the page must be
        // able to ask before, or without, a session, and the value names a build and nothing else.
        app.MapGet("/api/build", () => Results.Ok(new { id = AppBuild.Id })).AllowAnonymous();

        app.MapGroup("/api/integration");
    }
}
