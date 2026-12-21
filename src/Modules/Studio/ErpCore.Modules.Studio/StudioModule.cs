using ErpCore.Modules.Studio.Infrastructure;
using ErpCore.Infrastructure.Modules;
using ErpCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Modules.Studio;

public sealed class StudioModule : IModule
{
    public string Name => "Studio";

    public void Register(IServiceCollection services, IConfiguration config) =>
        services.AddModuleDbContext<StudioDbContext>(config);

    public void MapEndpoints(IEndpointRouteBuilder app) => app.MapGroup("/api/studio");
}
