using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Inventory.Domain;

namespace ErpCore.Modules.Inventory.Application.OpeningFile;

/// <summary>
/// What is wrong with a row. <c>Field</c> and <c>Column</c> say where, <c>Rows</c> names the other rows of the same product, and the
/// document is the opening stock document the row disagrees with. A message never repeats a cost: not everyone may read one.
/// </summary>
internal sealed record OpeningRowError(
    string? Field,
    int? Column,
    string Code,
    string Message,
    IReadOnlyList<int>? Rows = null,
    Guid? DocumentId = null,
    string? DocumentNumber = null);

/// <summary>A warehouse as a row names it.</summary>
internal sealed record OpeningWarehouse(Guid Id, string Code, string Name, bool IsActive);

/// <summary>
/// One row of an opening stock file. The numbers are rounded once, where they are read, so the preview, the comparison with what is
/// loaded already and the posting all see the same figures. An empty quantity or cost is 0.
/// </summary>
internal sealed class OpeningFileRow(int number)
{
    /// <summary>The row as the spreadsheet numbers it.</summary>
    public int Number { get; } = number;

    public string? WarehouseCode { get; set; }

    public string? ProductCode { get; set; }

    public decimal Quantity { get; set; }

    public decimal UnitCost { get; set; }

    /// <summary>The file holds more than four decimals in the quantity or the cost.</summary>
    public bool IsRounded { get; set; }

    public OpeningWarehouse? Warehouse { get; set; }

    public ProductInfo? Product { get; set; }

    public List<OpeningRowError> Errors { get; } = [];

    /// <summary>The warehouse and product; asked only of a row without errors, which has both.</summary>
    public (Guid Warehouse, Guid Product) Pair => (Warehouse!.Id, Product!.Id);

    /// <summary>The cost the ledger gets; asked only of a row without errors, whose figures are in range.</summary>
    public decimal TotalCost => StockCosting.Round(Quantity * UnitCost, StockCosting.TotalDecimals);
}
