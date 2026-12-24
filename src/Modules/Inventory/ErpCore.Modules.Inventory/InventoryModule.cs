using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Modules;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Endpoints;
using ErpCore.Modules.Inventory.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Modules.Inventory;

public sealed class InventoryModule : IModule
{
    public string Name => "Inventory";

    public void Register(IServiceCollection services, IConfiguration config)
    {
        services.AddModuleDbContext<InventoryDbContext>(config);
        services.AddIdempotency<InventoryDbContext>(config, "inventory", "inventory");
        services.AddPermissions(InventoryPermissions.All);

        // One posting service, published as the contract Sales uses and as the concrete type the count path needs.
        services.AddScoped<StockPostingService>();
        services.AddScoped<IStockService>(provider => provider.GetRequiredService<StockPostingService>());
        services.AddScoped<IStockDocumentService, StockDocumentService>();
        services.AddScoped<IStockQuery, StockQuery>();
        services.AddScoped<IProductUsageQuery, StockProductUsage>();
        services.AddScoped<IWarehouseQuery, WarehouseQuery>();
        services.AddScoped<IInventoryService, InventoryService>();
        services.AddScoped<ICostAccess, CostAccess>();
        services.AddScoped<IWarehouseCodes, WarehouseCodes>();
    }

    public void MapEndpoints(IEndpointRouteBuilder app) => app.MapGroup("/api/inventory").MapInventory().MapWarehouseCodes().MapInventoryExports();
}
