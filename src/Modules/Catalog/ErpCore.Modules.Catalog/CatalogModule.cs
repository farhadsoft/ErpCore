using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Modules;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Infrastructure.Records;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Catalog.Endpoints;
using ErpCore.Modules.Catalog.Infrastructure;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Modules.Catalog;

public sealed class CatalogModule : IModule
{
    public string Name => "Catalog";

    public void Register(IServiceCollection services, IConfiguration config)
    {
        services.AddModuleDbContext<CatalogDbContext>(config);
        services.AddPermissions(CatalogPermissions.All);
        services.AddScoped<ICatalogService, CatalogService>();
        services.AddScoped<IVatPolicyQuery, VatPolicyQuery>();
        services.AddScoped<IVatRateSettingsService, VatRateSettingsService>();
        services.AddScoped<IProductQuery, ProductQuery>();
        services.AddScoped<IProductGroupService, ProductGroupService>();
        services.AddScoped<IProductCodes, ProductCodes>();
        services.AddScoped<IRecordProvider>(provider => new ProductRecordProvider(
            provider.GetRequiredService<CatalogDbContext>(),
            provider.GetRequiredService<ITenantContext>(),
            provider.GetRequiredService<IClock>(),
            provider.GetRequiredService<ITenantProfileQuery>()));
    }

    public void MapEndpoints(IEndpointRouteBuilder app) => app.MapGroup("/api/catalog").MapCatalog().MapProductGroups().MapProductCodes().MapCatalogExports();
}
