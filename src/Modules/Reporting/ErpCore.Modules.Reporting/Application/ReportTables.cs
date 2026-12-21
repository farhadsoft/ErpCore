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
            ],
            [
                .. view.Rows.Select(row => (IReadOnlyList<ExportCell>)
                [
                    ExportCell.Of(row.Label),
                    ExportCell.Money(row.Net),
                    ExportCell.Money(row.Vat),
                    ExportCell.Money(row.Gross),
                    ExportCell.Quantity(row.Quantity),
                ]),
            ],
            [
                ExportCell.Of("Total"),
                ExportCell.Money(view.Totals.Net),
                ExportCell.Money(view.Totals.Vat),
                ExportCell.Money(view.Totals.Gross),
                ExportCell.Quantity(view.Totals.Quantity),
            ]);

    /// <summary>
    /// The stock report as a table: a Warehouse column with a breakdown, and Reserved and Free columns when the report has them
    /// (today), each in rows and in the total.
    /// </summary>
    public static ExportTable Stock(StockReportView view)
    {
        var breakdown = view.Grouping is not null;
        var reserved = view.TotalReserved is not null;
        List<ExportColumn> columns = breakdown ? [new ExportColumn("Warehouse", ExportCellKind.Text)] : [];
        columns.Add(new ExportColumn("Product", ExportCellKind.Text));
        columns.Add(new ExportColumn("Quantity", ExportCellKind.Quantity));
        columns.Add(new ExportColumn("Value", ExportCellKind.Money));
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
            cells.Add(ExportCell.Money(row.Value));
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

        total.Add(ExportCell.Quantity(view.TotalQuantity));
        total.Add(ExportCell.Money(view.TotalValue));
        if (reserved)
        {
            total.Add(ExportCell.Quantity(view.TotalReserved ?? 0m));
            total.Add(ExportCell.Quantity(view.TotalFree ?? 0m));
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

    private static string Label(string grouping) => grouping switch
    {
        "period" => "Month",
        "customer" => "Customer",
        _ => "Product",
    };
}
