using System.Globalization;
using ErpCore.Infrastructure.Export;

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
        List<ExportColumn> columns = breakdown ? [new ExportColumn("Warehouse", ExportCellKind.Text)] : [];
        columns.Add(new ExportColumn("Product", ExportCellKind.Text));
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

        IReadOnlyList<ExportCell> Row(StockRow row)
        {
            List<ExportCell> cells = breakdown ? [ExportCell.Of(row.WarehouseName ?? string.Empty)] : [];
            cells.Add(ExportCell.Of(row.ProductName));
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

            return cells;
        }

        List<ExportCell> total = [ExportCell.Of("Total")];
        if (breakdown)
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

        return new(
            $"Stock on hand {view.AsOf:yyyy-MM-dd}",
            $"stock-{view.AsOf:yyyy-MM-dd}",
            columns,
            [.. view.Rows.Select(Row)],
            total);
    }

    public static ExportTable Receivables(ReceivablesReportView view) =>
        new(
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
            ]);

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
        _ => code ?? string.Empty,
    });

    private static string Label(string grouping) => grouping switch
    {
        "period" => "Month",
        "customer" => "Customer",
        _ => "Product",
    };
}
