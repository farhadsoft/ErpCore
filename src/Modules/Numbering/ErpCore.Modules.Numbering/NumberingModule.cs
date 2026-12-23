using ErpCore.Infrastructure.Modules;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Numbering.Application;
using ErpCore.Modules.Numbering.Contracts;
using ErpCore.Modules.Numbering.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Modules.Numbering;

public sealed class NumberingModule : IModule
{
    public string Name => "Numbering";

    public void Register(IServiceCollection services, IConfiguration config)
    {
        services.AddModuleDbContext<NumberingDbContext>(config);
        services.AddScoped<INumberSeriesService, NumberSeriesService>();
        services.AddScoped<ICodeSeriesService, CodeSeriesService>();
    }

    public void MapEndpoints(IEndpointRouteBuilder app) => app.MapGroup("/api/numbering");
}
