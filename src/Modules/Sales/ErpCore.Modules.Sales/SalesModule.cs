using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Modules;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Sales.Application;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.Modules.Sales.Endpoints;
using ErpCore.Modules.Sales.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Modules.Sales;

public sealed class SalesModule : IModule
{
    public string Name => "Sales";

    public void Register(IServiceCollection services, IConfiguration config)
    {
        services.AddModuleDbContext<SalesDbContext>(config);
        services.AddIdempotency<SalesDbContext>(config, "sales", "sales");
        services.AddPermissions(SalesPermissions.All);
        services.AddScoped<ISalesService, SalesService>();
        services.AddScoped<PriceFloorCheck>();
        services.AddScoped<ISalesInvoiceQuery, SalesInvoiceQuery>();
        services.AddScoped<ISalesSearchQuery, SalesSearchQuery>();
        services.AddScoped<ICustomerOrderQuery, CustomerOrderQuery>();
        services.AddScoped<ISalesOrderNumbers, SalesOrderNumbers>();
        services.AddScoped<IProductUsageQuery, SalesProductUsage>();
        services.AddScoped<ICharacteristicOrderQuery, SalesCharacteristicOrders>();
        services.AddScoped<IJournalDueQuery, SalesJournalDue>();
        services.AddScoped<ReservationQuery>();
        services.AddScoped<IReservationQuery>(provider => provider.GetRequiredService<ReservationQuery>());
        services.AddScoped<IUnpostedSalesQuery, UnpostedSalesQuery>();
        services.AddScoped<IInvoiceDocuments, InvoiceDocuments>();
        services.AddScoped<IInvoiceSender, InvoiceSender>();
        services.AddScoped<IOldPriceSales, OldPriceSales>();
        services.AddScoped<IVatStatusService, VatStatusService>();
        services.AddScoped<IVatStatusReader, VatStatusReader>();
        services.AddScoped<IVatStatusQuery, VatStatusReader>();
        services.AddSingleton<ICompanyCreatedHandler, VatStatusAtSignUp>();
        // Catalog asks this before it unposts a price document (GH #775); it takes every answerer registered.
        services.AddScoped<IPriceDocumentDependants, InvoicePriceDependants>();
        services.AddOptions<SendOptions>()
            .Bind(config.GetSection(SendOptions.Section))
            .Validate(options => options.PerTenantPerHour > 0 && options.GlobalDailyCap > 0, "Sales:Send caps must be positive.")
            .ValidateOnStart();
    }

    public void MapEndpoints(IEndpointRouteBuilder app) => app.MapGroup("/api/sales").MapSales().MapSalesExports().MapVatStatus().MapOldPriceSales();
}
