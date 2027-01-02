using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Modules;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Import;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Audit.Contracts;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Inventory.Application.OpeningFile;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.Modules.Inventory.Endpoints;
using ErpCore.Modules.Inventory.Infrastructure;
using ErpCore.Modules.Ledger.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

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
        services.AddScoped<StockMoveDocuments>();
        services.AddScoped<SupplierPaymentAccess>();
        services.AddScoped<StockPostingService>();
        services.AddScoped<IStockService>(provider => provider.GetRequiredService<StockPostingService>());
        services.AddScoped<IStockDocumentService, StockDocumentService>();
        services.AddScoped<ITransferPosting, TransferPosting>();
        services.AddScoped<ITransferProgressQuery, TransferProgressQuery>();
        services.AddScoped<IOpeningStockImport, OpeningStockImportService>();
        services.AddScoped<OpeningCostPrices>();
        services.AddScoped<IOpeningStockGoods, OpeningStockGoods>();

        // Shared with every module that loads a file: one is read at a time in the process.
        services.TryAddSingleton<ImportLock>();
        services.TryAddSingleton<ImportSlot>();
        services.AddScoped<IStockQuery, StockQuery>();
        services.AddSingleton<StockBalancesStatus>();
        services.AddScoped<KeptBalances>();
        services.AddSingleton<StockBalancesCheck>();
        services.AddHostedService<StockBalancesCheckService>();
        services.AddHealthChecks().AddCheck<StockBalancesStatus>("stock_balances", tags: ["ready"]);
        services.AddScoped<IStockSearchQuery, StockSearchQuery>();
        services.AddScoped<IJournalDueQuery, StockJournalDue>();
        services.AddScoped<ISalesCostQuery, SalesCostQuery>();
        services.AddScoped<IProductUsageQuery, StockProductUsage>();
        services.AddScoped<StockCharacteristicUsage>();
        services.AddScoped<ICharacteristicStockQuery>(provider => provider.GetRequiredService<StockCharacteristicUsage>());
        services.AddScoped<ICharacteristicSwitchQuery>(provider => provider.GetRequiredService<StockCharacteristicUsage>());
        services.AddScoped<ICharacteristicLines, CharacteristicLines>();
        services.AddScoped<IWarehouseQuery, WarehouseQuery>();
        services.AddScoped<IGoodsReceiptDates, GoodsReceiptDates>();
        services.AddScoped<ISupplierReceiptQuery, SupplierReceiptQuery>();
        services.AddScoped<IInventoryService, InventoryService>();
        services.AddScoped<ICostAccess, CostAccess>();
        // The audit log is one more read that carries costs (ERPCO-816): without the right it shows that a cost was there, not how much.
        services.AddSingleton(Costs(nameof(StockMovement), nameof(StockMovement.UnitCost), nameof(StockMovement.TotalCost)));
        services.AddSingleton(Costs(nameof(StockBalance), nameof(StockBalance.TotalCost), nameof(StockBalance.LastUnitCost)));
        services.AddSingleton(Costs(nameof(StockDocumentDraftLine), nameof(StockDocumentDraftLine.UnitCost)));
        services.AddSingleton(Costs(nameof(StockTransferReceiptLine), nameof(StockTransferReceiptLine.Cost)));
        services.AddScoped<IWarehouseCodes, WarehouseCodes>();
        services.AddScoped<IStockStates, StockStates>();
    }

    public void MapEndpoints(IEndpointRouteBuilder app) =>
        app.MapGroup("/api/inventory").MapInventory().MapOpeningStockImport().MapWarehouseCodes().MapStockStates().MapInventoryExports();

    private static AuditFieldMask Costs(string entity, params string[] fields) => new(entity, fields, InventoryPermissions.CostRead);
}
