using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Application.OpeningFile;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>Reads the goods, the warehouse's code and the known costs for the filled template (ERPCO-959). It writes nothing.</summary>
internal sealed class OpeningStockGoods(
    InventoryDbContext db,
    IProductQuery products,
    OpeningCostPrices costs,
    ITenantProfileQuery profiles,
    IClock clock) : IOpeningStockGoods
{
    public async Task<OpeningGoodsCount> CountAsync(CancellationToken cancellationToken) =>
        Count((await products.GoodsAsync(0, 0, cancellationToken)).Total);

    public async Task<Result<OpeningGoods>> ReadAsync(Guid warehouseId, int part, CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } company)
        {
            return Result.Failure<OpeningGoods>(new Error("inventory.tenant_required", "Stock is posted inside a company."));
        }

        var warehouse = await db.Warehouses.AsNoTracking()
            .Where(warehouse => warehouse.Id == new WarehouseId(warehouseId) && warehouse.IsActive)
            .Select(warehouse => warehouse.Code)
            .FirstOrDefaultAsync(cancellationToken);
        if (warehouse is null)
        {
            return Result.Failure<OpeningGoods>(StockPostingService.WarehouseNotFound("/warehouseId"));
        }

        var count = await CountAsync(cancellationToken);
        if (part < 1 || part > count.Files)
        {
            var message = $"There is no file {part}: the goods take {count.Files} file(s) of at most {count.RowsPerFile} rows.";
            return Result.Failure<OpeningGoods>(new Error(
                "inventory.opening_template_part",
                message,
                new Dictionary<string, IReadOnlyList<string>> { ["/part"] = [message] },
                new Dictionary<string, object?> { ["part"] = part, ["files"] = count.Files }));
        }

        var goods = (await products.GoodsAsync((part - 1) * count.RowsPerFile, count.RowsPerFile, cancellationToken)).Goods;
        var known = await costs.OnAsync(
            [.. goods.Select(product => product.Id)],
            CompanyTime.Today(clock.UtcNow, company.TimeZone),
            company.BaseCurrency.Code,
            cancellationToken);
        return Result.Success(new OpeningGoods(
            warehouse,
            part,
            count.Files,
            [.. goods.Select(product => new OpeningGoodsRow(
                product.Code, product.Name, product.UnitCode, known.TryGetValue(product.Id, out var cost) ? cost : null))]));
    }

    private static OpeningGoodsCount Count(int goods) => new(goods, OpeningFileReader.Limits.Rows);
}
