using ErpCore.Modules.Rules.Infrastructure;
using ErpCore.Infrastructure.Modules;
using ErpCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Modules.Rules;

public sealed class RulesModule : IModule
{
    public string Name => "Rules";

    public void Register(IServiceCollection services, IConfiguration config) =>
        services.AddModuleDbContext<RulesDbContext>(config);

    public void MapEndpoints(IEndpointRouteBuilder app) => app.MapGroup("/api/rules");
}
