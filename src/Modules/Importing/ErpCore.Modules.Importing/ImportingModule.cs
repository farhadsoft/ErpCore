using ErpCore.Modules.Importing.Infrastructure;
using ErpCore.Infrastructure.Modules;
using ErpCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Modules.Importing;

public sealed class ImportingModule : IModule
{
    public string Name => "Importing";

    public void Register(IServiceCollection services, IConfiguration config) =>
        services.AddModuleDbContext<ImportingDbContext>(config);

    public void MapEndpoints(IEndpointRouteBuilder app) => app.MapGroup("/api/importing");
}
