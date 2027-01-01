namespace ErpCore.Infrastructure.Import;

/// <summary>One total row of a file: its number, and the word that says so as it is written.</summary>
public sealed record ImportTotalRow(int Row, string Word);

/// <summary>
/// The rows that only add up the others (ERPCO-995). A row is one when a cell of it is a word for a total and nothing else in it is text,
/// so a product that is called so, and has a code, is still a product. What is left out is always listed for the person, who can keep it.
/// </summary>
public static class ImportTotals
{
    private static readonly HashSet<string> Words =
    [
        .. new[]
        {
            "Cəm", "Cəmi", "Yekun", "Ümumi", "Ümumi cəmi", "Ümumi cəm", "Yekun cəmi", "Cəmi məbləğ", "Yekun məbləğ",
            "Total", "Totals", "Grand total", "Subtotal", "Sum",
            "Всього", "Усього", "Разом", "Підсумок", "Загалом", "Итого", "Всего", "Итог",
            "Razem", "Suma", "Ogółem", "Łącznie",
        }.Select(ImportText.Fold),
    ];

    /// <summary>
    /// The sheet with its total rows listed and, unless <paramref name="choice"/> keeps them, left out. <paramref name="key"/> is the field
    /// that every row must have: where its column is known, a row without it may be a total anywhere in the file when
    /// <paramref name="anywhere"/> is set. Otherwise only the last row may be one.
    /// </summary>
    public static ImportSheet Without(
        ImportSheet sheet, IReadOnlyList<ImportMatch> matches, string key, ImportChoice choice, bool anywhere = true)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(matches);
        ArgumentNullException.ThrowIfNull(choice);
        var column = matches.FirstOrDefault(match => match.Bound == key)?.Index;
        var totals = new List<ImportTotalRow>();
        foreach (var (index, row) in sheet.Rows.Index())
        {
            if (WordOf(row) is not { } word)
            {
                continue;
            }

            var isLast = index == sheet.Rows.Count - 1;
            var isTotal = column is { } at && !row[at].IsEmpty
                ? isLast && IsWord(row[at])
                : isLast || (anywhere && column is not null);
            if (isTotal)
            {
                totals.Add(new ImportTotalRow(row.Number, word));
            }
        }

        if (totals.Count == 0)
        {
            return sheet;
        }

        var numbers = totals.Select(total => total.Row).ToHashSet();
        return choice.KeepsTotals
            ? sheet with { Totals = totals }
            : sheet with { Totals = totals, LeftOut = totals, Rows = [.. sheet.Rows.Where(row => !numbers.Contains(row.Number))] };
    }

    private static string? WordOf(ImportRow row)
    {
        string? word = null;
        foreach (var cell in row.Cells)
        {
            if (IsWord(cell))
            {
                word ??= cell.Text;
            }
            else if (cell.Kind is ImportCellKind.Date or ImportCellKind.Boolean
                || (cell.Kind == ImportCellKind.Text && cell.Text.Any(char.IsLetter) && !char.IsDigit(cell.Text[0])))
            {
                return null;
            }
        }

        return word;
    }

    private static bool IsWord(ImportCell cell) =>
        cell.Kind == ImportCellKind.Text && Words.Contains(ImportText.Fold(cell.Text).TrimEnd(':', '.', '-', '=', ' '));
}
