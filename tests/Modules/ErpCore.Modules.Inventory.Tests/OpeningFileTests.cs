using System.Text;
using ErpCore.Infrastructure.Import;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Inventory.Application.OpeningFile;

namespace ErpCore.Modules.Inventory.Tests;

/// <summary>What an opening stock file says, row by row, before any stock is looked at, and what a load does with each row.</summary>
public sealed class OpeningFileTests
{
    private const string Header = "warehouse,code,quantity,unitCost";

    private static readonly OpeningWarehouse Main = new(Guid.CreateVersion7(), "MAIN", "Main", IsActive: true);

    private static readonly ProductInfo Goods = Product("P-1");

    [Theory]
    [InlineData("Warehouse,Code,Quantity,Unit cost (excl. VAT),Name")]
    [InlineData("Anbar,Kod,Miqdar,Maya dəyəri (ƏDV-siz),Ad")]
    [InlineData("Склад,Код,Кількість,Собівартість (без ПДВ),Назва")]
    [InlineData("Magazyn,Kod,Ilość,Koszt jednostkowy (bez VAT),Nazwa")]
    public void A_header_is_read_in_every_interface_language(string header)
    {
        var row = Assert.Single(Rows($"{header}\nMAIN,P-1,5,\"10,5\",Cable"));

        Assert.Empty(row.Errors);
        Assert.Equal((5m, 10.5m, 52.5m), (row.Quantity, row.UnitCost, row.TotalCost));
    }

    [Fact]
    public void Every_wrong_header_is_named_at_once()
    {
        var refused = Read("warehouse,code,code,stock,unitCost\nMAIN,P-1,1,1,1");

        Assert.Equal("metadata.import_header_invalid", refused.Error!.Code);
        var columns = Assert.IsAssignableFrom<IEnumerable<ImportHeaderProblem>>(refused.Error.Extensions!["columns"]);
        Assert.Equal(["code repeated", "stock unknown", "quantity missing"], columns.Select(column => $"{column.Header ?? column.Field} {column.Problem}"));
    }

    [Theory]
    [InlineData(",P-1,1,1", "inventory.opening_row_required")]
    [InlineData("MAIN,,1,1", "inventory.opening_row_required")]
    [InlineData("OTHER,P-1,1,1", "inventory.opening_row_warehouse")]
    [InlineData("CLOSED,P-1,1,1", "inventory.opening_row_warehouse")]
    [InlineData("MAIN,main,1,1", "inventory.opening_row_product")]
    [InlineData("MAIN,OLD,1,1", "inventory.opening_row_product")]
    [InlineData("MAIN,WORK,1,1", "inventory.opening_row_service")]
    [InlineData("MAIN,P-1,five,1", "inventory.opening_row_number")]
    [InlineData("MAIN,P-1,-1,1", "inventory.opening_row_negative")]
    [InlineData("MAIN,P-1,1,-0.00001", "inventory.opening_row_negative")]
    [InlineData("MAIN,P-1,100000000000000,1", "inventory.opening_row_range")]
    [InlineData("MAIN,P-1,0.00001,1", "inventory.opening_row_range")]
    [InlineData("MAIN,P-1,99999999999999,99999999999999", "inventory.opening_row_range")]
    [InlineData("MAIN,P-1,1,1,x", "metadata.import_cell_without_header")]
    public void A_row_that_cannot_be_loaded_says_why(string row, string code) =>
        Assert.Equal(code, Assert.Single(Assert.Single(Rows($"{Header}\n{row}")).Errors).Code);

    [Fact]
    public void A_product_twice_in_a_warehouse_is_wrong_in_every_row_that_has_it()
    {
        var rows = Rows($"{Header}\nMAIN,P-1,1,1\nMAIN,P-2,1,1\nMAIN,P-1,2,1");

        Assert.Equal([1, 0, 1], rows.Select(row => row.Errors.Count));
        Assert.Equal([2, 4], rows[0].Errors[0].Rows!);
        Assert.Equal("metadata.import_duplicate_row", rows[2].Errors[0].Code);
    }

    [Fact]
    public void Figures_are_rounded_to_four_decimals_and_the_row_says_so()
    {
        var rows = Rows($"{Header}\nMAIN,P-1,1.00005,2\nMAIN,P-2,1.0001,2.00000");

        Assert.Equal((1.0001m, true), (rows[0].Quantity, rows[0].IsRounded));
        Assert.Equal((1.0001m, false), (rows[1].Quantity, rows[1].IsRounded));
    }

    /// <summary>The rule for a product by what the warehouse holds of it and what the file says.</summary>
    [Theory]
    [InlineData("nothing", "5,10", "new", null)]
    [InlineData("nothing", "0,10", "empty", null)]
    [InlineData("nothing", ",", "empty", null)]
    [InlineData("nothing", "5,0", "invalid", "inventory.opening_row_cost")]
    [InlineData("nothing", "5,0.00001", "invalid", "inventory.opening_row_cost")]
    [InlineData("moved", "5,10", "invalid", "inventory.opening_row_moved")]
    [InlineData("moved", "0,0", "empty", null)]
    [InlineData("opened", "5,10", "existing", null)]
    [InlineData("opened", "4,10", "invalid", "inventory.opening_row_differs")]
    [InlineData("opened", "5,11", "invalid", "inventory.opening_row_differs")]
    [InlineData("opened", "0,0", "invalid", "inventory.opening_row_differs")]
    [InlineData("opened and moved", "5,10", "existing", null)]
    [InlineData("opened and moved", "4,10", "invalid", "inventory.opening_row_locked")]
    [InlineData("opened with a moved one", "4,10", "invalid", "inventory.opening_row_locked")]
    public void What_a_load_does_with_a_row(string stock, string figures, string outcome, string? code)
    {
        var document = Guid.CreateVersion7();
        var pair = (Main.Id, Goods.Id);
        var other = (Main.Id, Guid.CreateVersion7());
        var openings = new Dictionary<(Guid, Guid), LiveOpening>();
        if (stock.StartsWith("opened", StringComparison.Ordinal))
        {
            openings[pair] = new LiveOpening(document, "IQ/2026/0001", 5m, 10m);
            openings[other] = new LiveOpening(document, "IQ/2026/0001", 1m, 1m);
        }

        HashSet<(Guid, Guid)> moved = stock switch
        {
            "moved" or "opened and moved" => [pair],
            "opened with a moved one" => [other],
            _ => [],
        };

        var row = Assert.Single(OpeningFileCheck.Run(Rows($"{Header}\nMAIN,P-1,{figures}"), new OpeningStockState(openings, moved)));

        Assert.Equal((outcome, code), (row.Outcome, row.Errors.SingleOrDefault()?.Code));
        Assert.DoesNotContain(row.Errors, error => error.Message.Contains("11", StringComparison.Ordinal));
    }

    private static IReadOnlyList<OpeningFileRow> Rows(string csv)
    {
        var rows = Read(csv).Value;
        OpeningFileReader.Resolve(
            rows,
            new Dictionary<string, OpeningWarehouse>
            {
                ["MAIN"] = Main,
                ["CLOSED"] = new(Guid.CreateVersion7(), "CLOSED", "Closed", IsActive: false),
            },
            new[] { Goods, Product("P-2"), Product("OLD", isActive: false), Product("WORK", ProductKinds.Service) }
                .ToDictionary(product => product.Code));
        return rows;
    }

    private static ErpCore.SharedKernel.Result<IReadOnlyList<OpeningFileRow>> Read(string csv) =>
        OpeningFileReader.Read(ImportFileReader.ReadCsv(Encoding.UTF8.GetBytes(csv), OpeningFileReader.Limits).Value);

    private static ProductInfo Product(string code, string kind = ProductKinds.Goods, bool isActive = true) =>
        new(Guid.CreateVersion7(), code, kind, "pcs", "18", isActive, code);
}
