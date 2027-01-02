using System.Text.Json.Serialization;
using ErpCore.Infrastructure.Import;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Inventory.Domain;

namespace ErpCore.Modules.Inventory.Application.OpeningFile;

/// <summary>
/// What is wrong with a row. <c>Field</c> and <c>Column</c> say where, <c>Rows</c> names the other rows of the same product, and
/// <c>Typed</c> is what the cell holds. A message never repeats a cost, and <see cref="WithoutCost"/> is for a caller who may not
/// read one. <c>Meant</c> holds what to write in place of a cost with two readings, or the company's codes that the cell may have
/// held before a spreadsheet dropped their zeros, and
/// <c>Warehouses</c> the warehouses a row may name instead of the one it wrote, each as its code and name.
/// </summary>
internal sealed record OpeningRowError(
    string? Field,
    int? Column,
    string Code,
    string Message,
    IReadOnlyList<int>? Rows = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Typed = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Meant = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Warehouses = null)
{
    /// <summary>The same fault without what may be a cost: a cell of the cost column, or one under no column name at all.</summary>
    public OpeningRowError WithoutCost() =>
        Field == OpeningFileReader.UnitCost || Code == ImportCellRules.WithoutHeader.Code ? this with { Typed = null, Meant = null } : this;
}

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

    /// <summary>The code was a number in the spreadsheet, so it may have lost the zeros it starts with.</summary>
    public bool IsWarehouseNumber { get; set; }

    public string? ProductCode { get; set; }

    /// <summary>As <see cref="IsWarehouseNumber"/>, for the product.</summary>
    public bool IsProductNumber { get; set; }

    /// <summary>The value of the product's characteristic as the cell writes it, or null when the cell is empty or absent.</summary>
    public string? CharacteristicText { get; set; }

    /// <summary>
    /// The value the row is about. A value the product does not have yet holds a made-up id, which no movement has, until a load
    /// creates the value: see <see cref="IsNewValue"/>.
    /// </summary>
    public Guid? CharacteristicId { get; set; }

    /// <summary>Two texts that are one value have one key.</summary>
    public string? ValueKey { get; set; }

    public bool IsNewValue { get; set; }

    /// <summary>The product tracks a value and the row names none that can be read, so which pieces it is about is not known.</summary>
    public bool IsValueUnknown { get; set; }

    public decimal Quantity { get; set; }

    public decimal UnitCost { get; set; }

    /// <summary>What the cost cell holds, for the refusal of a cost that reads as a number.</summary>
    public string? TypedUnitCost { get; set; }

    /// <summary>The file holds more than four decimals in the quantity or the cost.</summary>
    public bool IsRounded { get; set; }

    public OpeningWarehouse? Warehouse { get; set; }

    public ProductInfo? Product { get; set; }

    public List<OpeningRowError> Errors { get; } = [];

    /// <summary>The warehouse and the product are both known, which they are on every row without errors.</summary>
    public bool IsPlaced => Warehouse is not null && Product is not null;

    /// <summary>The warehouse and product; asked only of a row that has both (<see cref="IsPlaced"/>).</summary>
    public (Guid Warehouse, Guid Product) Pair => (Warehouse!.Id, Product!.Id);

    /// <summary>What a row's book is kept by: the warehouse, the product and the value, if it names one.</summary>
    public (Guid Warehouse, Guid Product, Guid? Characteristic) Key => (Warehouse!.Id, Product!.Id, CharacteristicId);

    /// <summary>The cost the ledger gets; and the range check asks it of every row: a figure that was refused is 0.</summary>
    public decimal TotalCost => StockCosting.Round(Quantity * UnitCost, StockCosting.TotalDecimals);
}
