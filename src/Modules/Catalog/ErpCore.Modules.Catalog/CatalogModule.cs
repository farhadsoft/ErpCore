using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Import;
using ErpCore.Infrastructure.Modules;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Infrastructure.Records;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Audit.Contracts;
using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Catalog.Domain;
using ErpCore.Modules.Catalog.Endpoints;
using ErpCore.Modules.Catalog.Infrastructure;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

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
        services.AddScoped<IPriceDocumentSearchQuery, PriceDocumentSearchQuery>();
        services.AddScoped<IPriceListQuery, PriceListQuery>();
        services.AddScoped<ICostPriceListQuery, CostPriceListQuery>();
        services.AddScoped<StandardPriceTypes>();
        services.AddScoped<IPriceSettingService, PriceSettingService>();
        services.AddScoped<IPriceFillService, PriceFillService>();
        services.AddScoped<IPriceFileService, PriceFileService>();
        services.TryAddSingleton<ImportLock>();
        services.TryAddSingleton<ImportSlot>();
        services.AddSingleton<StandardPriceTypesRunner>();
        services.AddSingleton<ICompanyCreatedHandler>(provider => provider.GetRequiredService<StandardPriceTypesRunner>());
        services.AddHostedService<StandardPriceTypesStartup>();
        services.AddSingleton<ICompanyCreatedHandler, DefaultVatRateAtSignUp>();
        // An edited price is logged without its list, so without the cost permission no price in the trail is shown.
        services.AddSingleton(new AuditFieldMask(nameof(PriceListItem), [nameof(PriceListItem.UnitPrice)], InventoryPermissions.CostRead));
        services.AddSingleton(new AuditFieldMask(
            nameof(PriceSettingCell),
            [nameof(PriceSettingCell.NewUnitPrice), nameof(PriceSettingCell.PreviousUnitPrice)],
            InventoryPermissions.CostRead));
        services.AddSingleton(new AuditFieldMask(nameof(ProductCardPrice), [nameof(ProductCardPrice.UnitPrice)], InventoryPermissions.CostRead));
        services.AddScoped<IProductPriceHistory, ProductPriceHistory>();
        services.AddScoped<ProductGroupService>();
        services.AddScoped<IProductGroupService>(provider => provider.GetRequiredService<ProductGroupService>());
        services.AddScoped<IProductVatRateService, ProductVatRateService>();
        services.AddScoped<ProductCharacteristicService>();
        services.AddScoped<IProductCharacteristicService>(provider => provider.GetRequiredService<ProductCharacteristicService>());
        services.AddScoped<IProductCharacteristics>(provider => provider.GetRequiredService<ProductCharacteristicService>());
        services.AddScoped<IProductCodes, ProductCodes>();
        services.AddScoped<ProductArticles>();
        services.AddScoped<IProductArticles>(provider => provider.GetRequiredService<ProductArticles>());
        services.AddScoped<IRecordProvider>(provider => new ProductRecordProvider(
            provider.GetRequiredService<CatalogDbContext>(),
            provider.GetRequiredService<ITenantContext>(),
            provider.GetRequiredService<IClock>(),
            provider.GetRequiredService<ITenantProfileQuery>(),
            provider.GetRequiredService<IProductCodes>(),
            provider.GetRequiredService<IVatStatusQuery>(),
            provider.GetServices<IProductUsageQuery>(),
            provider.GetRequiredService<ProductGroupService>(),
            provider.GetRequiredService<ProductArticles>(),
            provider.GetRequiredService<ITenantAccessResolver>(),
            provider.GetRequiredService<TenantContext>(),
            provider.GetRequiredService<ICharacteristicSwitchQuery>()));
    }

    public void MapEndpoints(IEndpointRouteBuilder app) => app.MapGroup("/api/catalog").ScopeNotLocationData("products, prices, units and their settings are shared by every location").MapCatalog().MapPriceSetting().MapPriceFile().MapProductGroups().MapProductCharacteristics().MapProductCodes().MapProductArticles().MapProductVatRates().MapCatalogExports();
}
