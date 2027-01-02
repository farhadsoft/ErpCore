using System.Globalization;
using ErpCore.Infrastructure.Export;
using ErpCore.Modules.Inventory.Contracts;

namespace ErpCore.Modules.Reporting.Application;

/// <summary>
/// The report views flattened into the table a file writer prints. The totals row is the same arithmetic the JSON carries, so a
/// spreadsheet and the screen cannot disagree; every money cell is a typed number, never a preformatted string.
/// </summary>
internal static class ReportTables
{
    public static ExportTable Sales(SalesReportView view) =>
        new(
            $"Sales report {view.From:yyyy-MM-dd}..{view.To:yyyy-MM-dd} by {view.Grouping}",
            $"sales-{view.From:yyyy-MM-dd}-{view.To:yyyy-MM-dd}-{view.Grouping}",
            [
                new ExportColumn(Label(view.Grouping), ExportCellKind.Text),
                new ExportColumn("Net", ExportCellKind.Money),
                new ExportColumn("VAT", ExportCellKind.Money),
                new ExportColumn("Gross", ExportCellKind.Money),
                new ExportColumn("Quantity", ExportCellKind.Quantity),
                new ExportColumn("Unit", ExportCellKind.Text),
            ],
            [
                .. view.Rows.Select(row => (IReadOnlyList<ExportCell>)
                [
                    ExportCell.Of(row.Label),
                    ExportCell.Money(row.Net),
                    ExportCell.Money(row.Vat),
                    ExportCell.Money(row.Gross),
                    Quantity(row.Quantity),
                    Unit(row.Unit),
                ]),
            ],
            [
                ExportCell.Of("Total"),
                ExportCell.Money(view.Totals.Net),
                ExportCell.Money(view.Totals.Vat),
                ExportCell.Money(view.Totals.Gross),
                Quantity(view.Totals.Quantity),
                Unit(view.Totals.Unit),
            ]);

    /// <summary>
    /// The stock report as a table: a Warehouse column with a breakdown, and Reserved and Free columns when the report has them
    /// (today), each in rows and in the total. The Value column is there only when the report carries cost.
    /// </summary>
    public static ExportTable Stock(StockReportView view)
    {
        var breakdown = view.Grouping is not null;
        // A mixed-unit report has no reserved total, so the rows say too whether there are reservations.
        var reserved = view.TotalReserved is not null || view.Rows.Any(row => row.Reserved is not null);
        var cost = view.TotalValue is not null;
        var onTheWay = view.Rows.Any(row => row.OnTheWay is not null);
        var split = view.Rows.Any(row => row.Parts is not null);
        List<ExportColumn> columns = breakdown ? [new ExportColumn("Warehouse", ExportCellKind.Text)] : [];
        columns.Add(new ExportColumn("Product", ExportCellKind.Text));
        if (onTheWay)
        {
            columns.Add(new ExportColumn("On the way", ExportCellKind.Text));
        }

        columns.Add(new ExportColumn("Quantity", ExportCellKind.Quantity));
        columns.Add(new ExportColumn("Unit", ExportCellKind.Text));
        if (cost)
        {
            columns.Add(new ExportColumn("Value", ExportCellKind.Money));
        }

        if (reserved)
        {
            columns.Add(new ExportColumn("Reserved", ExportCellKind.Quantity));
            columns.Add(new ExportColumn("Free", ExportCellKind.Quantity));
        }

        // The parts of a row have their own column, so adding up Quantity still gives the stock once.
        if (split)
        {
            columns.Add(new ExportColumn("Series", ExportCellKind.Text));
            columns.Add(new ExportColumn("State", ExportCellKind.Text));
            columns.Add(new ExportColumn("Of which", ExportCellKind.Quantity));
        }

        List<ExportCell> Row(StockRow row)
        {
            // Goods on the way are in no warehouse, so the Warehouse column stays empty and summing by it leaves them out.
            List<ExportCell> cells = breakdown ? [ExportCell.Of(row.OnTheWay is null ? row.WarehouseName ?? string.Empty : string.Empty)] : [];
            cells.Add(ExportCell.Of(row.ProductName));
            if (onTheWay)
            {
                cells.Add(ExportCell.Of(row.OnTheWay switch
                {
                    "to" => $"On the way to {row.WarehouseName}",
                    "back" => $"Going back to {row.WarehouseName}",
                    _ => string.Empty,
                }));
            }

            cells.Add(ExportCell.Quantity(row.Quantity));
            cells.Add(Unit(row.Unit));
            if (cost)
            {
                cells.Add(ExportCell.Money(row.Value!.Value));
            }

            if (reserved)
            {
                cells.Add(ExportCell.Quantity(row.Reserved ?? 0m));
                cells.Add(ExportCell.Quantity(row.Free ?? 0m));
            }

            if (split)
            {
                cells.AddRange([ExportCell.Of(string.Empty), ExportCell.Of(string.Empty), Quantity(null)]);
            }

            return cells;
        }

        // A line under its row, naming the same warehouse and product, with only the part's quantity.
        IReadOnlyList<ExportCell> Part(StockRow row, StockPart part)
        {
            var cells = Row(row);
            var quantity = columns.FindIndex(column => column.Header == "Quantity");
            cells[quantity] = Quantity(null);
            foreach (var header in (string[])["Value", "Reserved", "Free"])
            {
                if (columns.FindIndex(column => column.Header == header) is var at and >= 0)
                {
                    cells[at] = Quantity(null);
                }
            }

            cells[^3] = ExportCell.Of(part.Characteristic ?? string.Empty);
            cells[^2] = ExportCell.Of(part.State);
            cells[^1] = ExportCell.Quantity(part.Quantity);
            return cells;
        }

        List<ExportCell> total = [ExportCell.Of("Total")];
        if (breakdown)
        {
            total.Add(ExportCell.Of(string.Empty));
        }

        if (onTheWay)
        {
            total.Add(ExportCell.Of(string.Empty));
        }

        total.Add(Quantity(view.TotalQuantity));
        total.Add(Unit(view.TotalUnit));
        if (view.TotalValue is { } value)
        {
            total.Add(ExportCell.Money(value));
        }

        if (reserved)
        {
            total.Add(Quantity(view.TotalReserved));
            total.Add(Quantity(view.TotalFree));
        }

        if (split)
        {
            total.AddRange([ExportCell.Of(string.Empty), ExportCell.Of(string.Empty), Quantity(null)]);
        }

        return new(
            $"Stock on hand {view.AsOf:yyyy-MM-dd}",
            $"stock-{view.AsOf:yyyy-MM-dd}",
            columns,
            [.. view.Rows.SelectMany(row => (IEnumerable<IReadOnlyList<ExportCell>>)[Row(row), .. (row.Parts ?? []).Select(part => Part(row, part))])],
            total);
    }

    public static ExportTable Receivables(ReceivablesReportView view)
    {
        var advances = view.OldAdvances.ToDictionary(row => row.CustomerId, row => row.Amount);
        var debtors = view.Rows.Select(row => row.CustomerId).ToHashSet();
        return new(
            $"Receivables {view.AsOf:yyyy-MM-dd}",
            $"receivables-{view.AsOf:yyyy-MM-dd}",
            [
                new ExportColumn("Customer", ExportCellKind.Text),
                new ExportColumn("Current", ExportCellKind.Money),
                new ExportColumn("1-30", ExportCellKind.Money),
                new ExportColumn("31-60", ExportCellKind.Money),
                new ExportColumn("61-90", ExportCellKind.Money),
                new ExportColumn("90+", ExportCellKind.Money),
                new ExportColumn("Credit balance", ExportCellKind.Money),
                new ExportColumn("Total", ExportCellKind.Money),
                new ExportColumn("Old advance", ExportCellKind.Money),
            ],
            [
                .. view.Rows.Select(row => (IReadOnlyList<ExportCell>)
                [
                    ExportCell.Of(row.CustomerName),
                    ExportCell.Money(row.Current),
                    ExportCell.Money(row.Days1To30),
                    ExportCell.Money(row.Days31To60),
                    ExportCell.Money(row.Days61To90),
                    ExportCell.Money(row.Over90),
                    ExportCell.Money(row.CreditBalance),
                    ExportCell.Money(row.Total),
                    ExportCell.Money(advances.GetValueOrDefault(row.CustomerId)),
                ]),
                .. view.OldAdvances.Where(row => !debtors.Contains(row.CustomerId)).Select(row => (IReadOnlyList<ExportCell>)
                [
                    ExportCell.Of(row.CustomerName),
                    .. Enumerable.Repeat(ExportCell.Money(0m), 7),
                    ExportCell.Money(row.Amount),
                ]),
            ],
            [
                ExportCell.Of("Total"),
                ExportCell.Money(view.Totals.Current),
                ExportCell.Money(view.Totals.Days1To30),
                ExportCell.Money(view.Totals.Days31To60),
                ExportCell.Money(view.Totals.Days61To90),
                ExportCell.Money(view.Totals.Over90),
                ExportCell.Money(view.Totals.CreditBalance),
                ExportCell.Money(view.Totals.Total),
                ExportCell.Money(view.OldAdvances.Sum(row => row.Amount)),
            ]);
    }

    /// <summary>Sales by product. A company without VAT has one amount column and no word about VAT.</summary>
    public static ExportTable ProductSales(ProductSalesView view)
    {
        IReadOnlyList<ExportCell> Row(string name, string code, string? unit, decimal? quantity, decimal net, decimal vat, decimal gross) =>
        [
            ExportCell.Of(name),
            ExportCell.Of(code),
            Unit(unit),
            Quantity(quantity),
            .. view.ShowVat
                ? (ExportCell[])[ExportCell.Money(net), ExportCell.Money(vat), ExportCell.Money(gross)]
                : [ExportCell.Money(gross)],
        ];

        return new(
            $"Sales by product {view.From:yyyy-MM-dd}..{view.To:yyyy-MM-dd}",
            $"sales-by-product-{view.From:yyyy-MM-dd}-{view.To:yyyy-MM-dd}",
            [
                .. ProductColumns,
                .. view.ShowVat
                    ? (ExportColumn[])
                    [
                        new ExportColumn("Net", ExportCellKind.Money),
                        new ExportColumn("VAT", ExportCellKind.Money),
                        new ExportColumn("Gross", ExportCellKind.Money),
                    ]
                    : [new ExportColumn("Amount", ExportCellKind.Money)],
            ],
            [.. view.Rows.Select(row => Row(row.Name, row.Code, row.Unit, row.Quantity, row.Net, row.Vat, row.Gross))],
            Row("Total", string.Empty, view.Totals.Unit, view.Totals.Quantity, view.Totals.Net, view.Totals.Vat, view.Totals.Gross));
    }

    /// <summary>
    /// Income by product. The cost and income of a row without a price say so, and the cost of a service is empty; the total leaves the
    /// rows without a price out of cost and income, as the screen does, and a line under it gives their sales. At a list's prices the
    /// cost column names the list.
    /// </summary>
    public static ExportTable ProductIncome(ProductIncomeView view)
    {
        IReadOnlyList<IReadOnlyList<ExportCell>> rows =
        [
            .. view.Rows.Select(row => (IReadOnlyList<ExportCell>)
            [
                ExportCell.Of(row.Product.Name),
                ExportCell.Of(row.Product.Code),
                Unit(row.Product.Unit),
                Quantity(row.Product.Quantity),
                ExportCell.Money(row.Product.Net),
                row.Cost is { } cost ? ExportCell.Money(cost) : ExportCell.Of(row.NoPrice ? NoPrice : string.Empty),
                row.Income is { } income ? ExportCell.Money(income) : ExportCell.Of(NoPrice),
            ]),
        ];
        IReadOnlyList<ExportCell> total =
        [
            ExportCell.Of("Total"),
            ExportCell.Of(string.Empty),
            Unit(view.Totals.Unit),
            Quantity(view.Totals.Quantity),
            ExportCell.Money(view.Totals.Net),
            ExportCell.Money(view.Totals.Cost),
            ExportCell.Money(view.Totals.Income),
        ];
        IReadOnlyList<ExportCell> leftOut =
        [
            ExportCell.Of("Of it without a price"),
            ExportCell.Of(string.Empty),
            ExportCell.Of(string.Empty),
            ExportCell.Of(string.Empty),
            ExportCell.Money(view.Totals.LeftOutNet),
            ExportCell.Of(string.Empty),
            ExportCell.Of(string.Empty),
        ];
        var hasLeftOut = view.Totals.NoPriceProducts > 0;
        return new(
            $"Income by product {view.From:yyyy-MM-dd}..{view.To:yyyy-MM-dd}",
            $"income-by-product-{view.From:yyyy-MM-dd}-{view.To:yyyy-MM-dd}",
            [
                .. ProductColumns,
                new ExportColumn("Sales", ExportCellKind.Money),
                new ExportColumn(view.PriceListName is { } list ? $"Cost (at {list})" : "Cost", ExportCellKind.Money),
                new ExportColumn("Income", ExportCellKind.Money),
            ],
            hasLeftOut ? [.. rows, total] : rows,
            hasLeftOut ? leftOut : total);
    }

    private const string NoPrice = "No price";

    private static readonly ExportColumn[] ProductColumns =
    [
        new("Product", ExportCellKind.Text),
        new("Code", ExportCellKind.Text),
        new("Unit", ExportCellKind.Text),
        new("Quantity", ExportCellKind.Quantity),
    ];

    /// <summary>A quantity cell, empty where the report would have to add different units.</summary>
    private static ExportCell Quantity(decimal? quantity) =>
        quantity is { } known ? ExportCell.Quantity(known) : ExportCell.Of(string.Empty);

    // The files are written in English, so a unit is its English name, not the UN/ECE code.
    private static ExportCell Unit(string? code) => ExportCell.Of(code switch
    {
        "C62" => "Piece",
        "KGM" => "Kilogram",
        "GRM" => "Gram",
        "LTR" => "Litre",
        "MTR" => "Metre",
        "MTK" => "Square metre",
        "HUR" => "Hour",
        "DAY" => "Day",
        "SET" => "Set",
        "KMT" => "Kilometre",
        "XBX" => "Box",
        "XPK" => "Pack",
        "XRO" => "Roll",
        _ => code ?? string.Empty,
    });

    private static string Label(string grouping) => grouping switch
    {
        "period" => "Month",
        "customer" => "Customer",
        _ => "Product",
    };
}
