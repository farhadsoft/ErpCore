using System.Globalization;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Application.DebtFile;

/// <summary>A file of old debts as the API answers it: amounts are decimal strings.</summary>
internal static class DebtFileWire
{
    public static object Preview(DebtFilePreview file, PartyRole role) => role == PartyRole.Customer
        ? new
        {
            entryDate = Text(file.EntryDate),
            currency = file.Currency,
            totalNumber = file.TotalNumber,
            totalDate = Text(file.TotalDate),
            counts = Totals(file.Totals),
            headerRow = file.Table.HeaderRow,
            totals = file.Table.LeftOut,
            remembered = file.Table.Remembered,
            rows = file.Rows.Select(row => new
            {
                row = row.Number,
                outcome = row.Outcome,
                name = row.Name,
                customerId = row.PartyId,
                customerName = row.PartyName,
                number = row.DebtNumber,
                documentDate = Text(row.DocumentDate),
                dueDate = Text(row.DueDate),
                amount = DecimalText.Amount(row.Amount),
                filled = row.Filled,
                errors = row.Errors,
            }),
        }
        : new
        {
            entryDate = Text(file.EntryDate),
            currency = file.Currency,
            counts = Totals(file.Totals),
            headerRow = file.Table.HeaderRow,
            totals = file.Table.LeftOut,
            remembered = file.Table.Remembered,
            documentsNotKept = file.Rows.Any(row => row.NamesDocument),
            suppliers = file.Rows
                .Where(row => row.Outcome == DebtOutcomes.New)
                .GroupBy(row => row.PartyId!.Value)
                .Select(own => new
                {
                    supplierId = own.Key,
                    supplierName = own.First().PartyName,
                    rows = own.Count(),
                    amount = DecimalText.Amount(own.Sum(row => row.Amount)),
                }),
            rows = file.Rows.Select(row => new
            {
                row = row.Number,
                outcome = row.Outcome,
                name = row.Name,
                supplierId = row.PartyId,
                supplierName = row.PartyName,
                amount = DecimalText.Amount(row.Amount),
                errors = row.Errors,
            }),
        };

    public static object Load(DebtFileLoad load) => new
    {
        entryDate = Text(load.EntryDate),
        currency = load.Currency,
        counts = Totals(load.Totals),
    };

    public static object Totals(DebtFileTotals totals) => new
    {
        rows = totals.Rows,
        toSave = totals.ToSave,
        empty = totals.Empty,
        invalid = totals.Invalid,
        filled = totals.Filled,
        parties = totals.Parties,
        amount = DecimalText.Amount(totals.Amount),
    };

    private static string? Text(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
