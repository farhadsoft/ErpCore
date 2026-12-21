using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Infrastructure.Modules;

/// <summary>
/// The single public type of a module implementation assembly: the host calls it to register the module's services
/// and to map its endpoints. Not a plugin contract; plugins implement <c>ErpCore.Contracts.V1.IErpPlugin</c>.
/// </summary>
public interface IModule
{
    string Name { get; }

    void Register(IServiceCollection services, IConfiguration config);

    void MapEndpoints(IEndpointRouteBuilder app);
}
