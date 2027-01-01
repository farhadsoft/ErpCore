using ErpCore.SharedKernel;

namespace ErpCore.Infrastructure.Import;

/// <summary>
/// Where the table of a file starts (ERPCO-995). Other programs write a title, a date or an empty row above the column names, so these
/// are looked for in the first <see cref="FirstRows"/> rows, or a person says which row they are in. The rows above are not loaded; every
/// row keeps the number the spreadsheet shows.
/// </summary>
internal static class ImportTable
{
    public const int FirstRows = 10;

    public static ImportSheet Of(
        IReadOnlyList<ImportRow> rows, ImportLimits limits, ImportChoice choice, Func<ImportCell, bool> isColumn)
    {
        ImportRow[] first = [.. rows.Where(row => row.Number <= FirstRows)];
        if (first.Length == 0)
        {
            throw new ImportRefusedException(new Error(
                "metadata.import_file_empty", $"The first {FirstRows} rows of the file are empty; one of them must hold the column names."));
        }

        var header = choice.HeaderRow is { } picked
            ? first.FirstOrDefault(row => row.Number == picked)
                ?? throw new ImportRefusedException(ImportChoice.Refusal($"Row {picked} of the file is empty, so it holds no column names. Pick another row."))
            : Header(first, rows[^1].Number, isColumn);
        ImportRow[] below = [.. rows.Where(row => row.Number > header.Number)];
        if (below.Length > limits.Rows)
        {
            throw ImportSheetBuilder.TooManyRows(limits);
        }

        var byNumber = first.ToDictionary(row => row.Number);
        return new ImportSheet(header.Cells, below)
        {
            HeaderRow = header.Number,
            FirstRows =
            [
                .. Enumerable.Range(1, Math.Min(FirstRows, rows[^1].Number))
                    .Select(number => byNumber.GetValueOrDefault(number) ?? new ImportRow(number, [])),
            ],
        };
    }

    /// <summary>
    /// The row with the most names a load knows, two at least, since a title may hold one by chance. Where nobody knows the names it is the
    /// first row of words with a row under it, then a row with one known name, then the first row that holds anything.
    /// </summary>
    private static ImportRow Header(ImportRow[] rows, int last, Func<ImportCell, bool> isColumn)
    {
        int Known(ImportRow row) => row.Cells.Count(cell => cell.Text.Length > 0 && isColumn(cell));
        var best = rows.MaxBy(Known)!;
        return Known(best) >= 2
            ? best
            : rows.FirstOrDefault(row => row.Number < last && row.Cells.Count(IsWord) >= 2)
                ?? (Known(best) == 1 ? best : rows[0]);
    }

    private static bool IsWord(ImportCell cell) =>
        cell.Kind == ImportCellKind.Text && cell.Text.Length > 0 && !char.IsDigit(cell.Text[0]);
}
