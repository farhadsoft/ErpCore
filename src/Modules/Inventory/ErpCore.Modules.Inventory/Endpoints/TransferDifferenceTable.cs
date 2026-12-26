using System.Globalization;
using ErpCore.Infrastructure.Export;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Inventory.Domain;

namespace ErpCore.Modules.Inventory.Endpoints;

/// <summary>The report of transfer differences as a file: the screen's rows, with the names a reader of a file cannot look up.</summary>
internal static class TransferDifferenceTable
{
    public static ExportTable Of(
        TransferDifferenceList list,
        IReadOnlyDictionary<Guid, string> warehouses,
        IReadOnlyDictionary<Guid, ProductLabel> products,
        bool seesCost)
    {
        var blank = ExportCell.Of(string.Empty);
        ExportCell Quantity(decimal? quantity) => quantity is { } value ? ExportCell.Quantity(value) : blank;
        ExportCell Money(decimal? amount) => amount is { } value ? ExportCell.Money(value) : blank;
        ExportCell Text(string? text) => ExportCell.Of(text ?? string.Empty);

        IReadOnlyList<ExportCell> Row(TransferDifferenceRow row)
        {
            var difference = row.Difference;
            var figures = difference.Figures;
            var product = products.GetValueOrDefault(difference.ProductId);
            return
            [
                Text(row.Number),
                ExportCell.Date(row.SentDate),
                Text(warehouses.GetValueOrDefault(row.FromWarehouseId)),
                Text(warehouses.GetValueOrDefault(row.ToWarehouseId)),
                Text(difference.LineNo?.ToString(CultureInfo.InvariantCulture)),
                ExportCell.Of(difference.ProductId),
                Text(product?.Code),
                Text(product?.Name),
                Text(product?.UnitCode),
                Text(string.Join(", ", difference.Reasons)),
                Text(difference.Note),
                Quantity(figures?.Short),
                Quantity(figures?.Damaged),
                Quantity(figures?.TakenIn),
                Quantity(figures?.SentBack),
                Quantity(figures?.NeverArrived),
                Quantity(figures?.WrittenOff),
                difference.WrittenOffOn is { } writtenOff ? ExportCell.Date(writtenOff) : blank,
                Quantity(figures?.StillOpen),
                Quantity(figures?.GoingBack),
                ExportCell.Date(difference.Recorded.Date),
                Text(difference.Recorded.Action),
                Text(difference.Recorded.By),
                Text(difference.Last?.Action),
                difference.Last is { } last ? ExportCell.Instant(last.At) : blank,
                Text(difference.Last?.By),
                .. seesCost
                    ? (ExportCell[])
                    [
                        Money(figures?.TakenInCost),
                        Money(figures?.SentBackCost),
                        Money(figures?.WrittenOffCost),
                        Money(figures?.StillOpenCost),
                        Text(list.Currency.Code),
                    ]
                    : [],
            ];
        }

        static ExportColumn Column(string name, ExportCellKind kind = ExportCellKind.Text) => new(name, kind);

        return new ExportTable(
            "Transfer differences",
            "transfer-differences",
            [
                Column("Document"),
                Column("Sent date", ExportCellKind.Date),
                Column("From"),
                Column("To"),
                Column("Line"),
                Column("Product id"),
                Column("Code"),
                Column("Product"),
                Column("Unit"),
                Column("Reason"),
                Column("Note"),
                Column("Short", ExportCellKind.Quantity),
                Column("Damaged", ExportCellKind.Quantity),
                Column("Taken in", ExportCellKind.Quantity),
                Column("Sent back", ExportCellKind.Quantity),
                Column("Of which never arrived", ExportCellKind.Quantity),
                Column("Written off", ExportCellKind.Quantity),
                Column("Written off on", ExportCellKind.Date),
                Column("Still open", ExportCellKind.Quantity),
                Column("Of which going back", ExportCellKind.Quantity),
                Column("Recorded on", ExportCellKind.Date),
                Column("Recorded action"),
                Column("Recorded by"),
                Column("Last action"),
                Column("Last action at", ExportCellKind.Date),
                Column("Last action by"),
                .. seesCost
                    ? (ExportColumn[])
                    [
                        Column("Taken in cost", ExportCellKind.Money),
                        Column("Sent back cost", ExportCellKind.Money),
                        Column("Written off cost", ExportCellKind.Money),
                        Column("Still open cost", ExportCellKind.Money),
                        Column("Currency"),
                    ]
                    : [],
            ],
            [.. list.Items.Select(Row)],
            null);
    }
}
