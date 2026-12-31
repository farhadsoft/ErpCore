using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Application.OpeningFile;

/// <summary>The company's goods as rows of the file opening stock is written into, so nobody types a code (ERPCO-959).</summary>
internal interface IOpeningStockGoods
{
    /// <summary>How many goods there are and how many files they take.</summary>
    Task<OpeningGoodsCount> CountAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The goods of one file, for an active warehouse; <paramref name="part"/> counts from 1. A cost is in it only for a caller who may
    /// see costs, and only from a cost list in the company's currency.
    /// </summary>
    Task<Result<OpeningGoods>> ReadAsync(Guid warehouseId, int part, CancellationToken cancellationToken);
}

/// <summary>The answer of the route the screen asks before it offers the files.</summary>
internal sealed record OpeningGoodsCount(int Goods, int RowsPerFile)
{
    /// <summary>One file at least: a company without goods gets the headers.</summary>
    public int Files => Math.Max(1, (Goods + RowsPerFile - 1) / RowsPerFile);
}

internal sealed record OpeningGoods(string WarehouseCode, int Part, int Parts, IReadOnlyList<OpeningGoodsRow> Rows);

/// <summary>One product of the file; <c>UnitCost</c> is null when it is not known or not for the caller.</summary>
internal sealed record OpeningGoodsRow(string Code, string Name, string UnitCode, decimal? UnitCost);
