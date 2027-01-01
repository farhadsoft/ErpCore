using System.Text.Json.Serialization;

namespace ErpCore.Infrastructure.Import;

/// <summary>
/// What a file holds before anything is decided about it (ERPCO-960): its columns with the field each would be, the fields it may carry,
/// and the words of a choice with what each would mean. It is made of the file and sent to whoever sent the file; nothing is saved.
/// </summary>
public sealed record ImportLook(
    int Rows,
    IReadOnlyList<ImportLookColumn> Columns,
    IReadOnlyList<ImportLookField> Fields,
    IReadOnlyList<ImportLookWord> Words,
    int WordCount)
{
    /// <summary>What stands for a cell that this caller may not see.</summary>
    private const string Withheld = "…";

    /// <summary>The row the column names are in.</summary>
    public int HeaderRow { get; init; } = 1;

    /// <summary>The first rows of the file, to pick another one from.</summary>
    public IReadOnlyList<ImportLookRow> FirstRows { get; init; } = [];

    /// <summary>The rows that look like totals. <see cref="Rows"/> does not count them unless they were asked to be kept.</summary>
    public IReadOnlyList<ImportTotalRow> Totals { get; init; } = [];

    /// <summary>Whether a column or word is as the company chose it for an earlier file.</summary>
    public bool Remembered { get; init; }

    /// <summary>How many different values of a column are shown.</summary>
    private const int Samples = 3;

    /// <summary>
    /// Puts the look together. <paramref name="shown"/> says whether the cells of a column may be shown, by the field it is or null for
    /// none; <paramref name="wordOf"/> says what a word of a field with options means; <paramref name="elsewhere"/> names the other loads
    /// that take a column with that header. A column with no header and no cell is not there.
    /// </summary>
    public static ImportLook Of(
        ImportSheet sheet,
        IReadOnlyList<ImportMatch> matches,
        IReadOnlyList<ImportLookField> fields,
        Func<string?, bool> shown,
        Func<string, string, string?>? wordOf = null,
        Func<string, IReadOnlyList<string>>? elsewhere = null)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(matches);
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(shown);
        var columns = new List<ImportLookColumn>();
        var words = new List<ImportLookWord>();
        foreach (var match in matches)
        {
            var filled = sheet.Rows.Any(row => !row[match.Index].IsEmpty);
            if (match.Header.IsEmpty && !filled)
            {
                continue;
            }

            columns.Add(new ImportLookColumn(
                match.Index + 1,
                Named(match.Header, shown(match.Field)),
                shown(match.Field)
                    ? [.. sheet.Rows.Select(row => ImportCellRules.Typed(row[match.Index].Text)).OfType<string>().Distinct().Take(Samples)]
                    : [],
                match.Field,
                match.Problem ?? (match.Header.IsEmpty && match.Field is null && !match.IsLeftOut ? "unnamed" : null),
                match.Bound is null && match.Header.Text.Length > 0 && elsewhere is not null ? elsewhere(match.Header.Text) : []));

            if (wordOf is not null && fields.FirstOrDefault(field => field.Name == match.Bound) is { Options.Count: > 0 } choice)
            {
                // A text longer than a refusal shows is no word of a choice; its row says so.
                words.AddRange(sheet.Rows
                    .Select(row => row[match.Index].Text)
                    .Where(text => text.Length > 0 && ImportCellRules.Typed(text) == text)
                    .GroupBy(ImportText.Fold)
                    .Select(same => new ImportLookWord(choice.Name, same.First(), wordOf(choice.Name, same.First()), same.Count())));
            }
        }

        // The words that mean nothing yet come first, so the cut never hides one of them behind a word that is known.
        return new ImportLook(
            sheet.Rows.Count,
            columns,
            fields,
            [.. words.OrderBy(word => word.Value is not null).Take(ImportChoice.MaxWords)],
            words.Count)
        {
            HeaderRow = sheet.HeaderRow,
            FirstRows =
            [
                .. sheet.FirstRows.Select(row => new ImportLookRow(
                    row.Number, [.. row.Cells.Select((cell, index) => Shown(cell, index, row.Number == sheet.HeaderRow))])),
            ],
            Totals = sheet.Totals,
        };

        string? Shown(ImportCell cell, int index, bool isHeader)
        {
            var visible = shown(index < matches.Count ? matches[index].Field : null);
            return isHeader ? Named(cell, visible) : visible || !cell.Text.Any(char.IsDigit) ? ImportCellRules.Typed(cell.Text) : Withheld;
        }
    }

    /// <summary>A row of figures can be picked for the header, so where the cells are withheld a name that starts with a digit is too.</summary>
    private static string? Named(ImportCell header, bool shown) =>
        shown || !header.Text.Any(char.IsDigit) || char.IsLetter(header.Text[0])
            ? ImportCellRules.Typed(header.Text)
            : Withheld;
}

/// <summary>
/// One column, counted from 1: its header, some of its values, the field it is, and what is wrong with it: unknown, ambiguous,
/// unsupported, repeated, suggested for a field that a person has to confirm, or unnamed for one without a header; in a file of debts
/// also balance and not_kept. <c>Elsewhere</c> names the other loads that take it.
/// </summary>
public sealed record ImportLookColumn(
    int Column, string? Header, IReadOnlyList<string> Samples, string? Field, string? Problem, IReadOnlyList<string> Elsewhere);

/// <summary>One of the first rows of a file with the start of each cell, null for an empty one.</summary>
public sealed record ImportLookRow(int Row, IReadOnlyList<string?> Cells);

/// <summary>A field a file may carry, in the caller's language; <c>Options</c> are the values of a choice.</summary>
public sealed record ImportLookField(
    string Name,
    string Label,
    bool Needed,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ImportLookOption>? Options = null);

public sealed record ImportLookOption(string Value, string Label);

/// <summary>One word of a choice, how many rows hold it, and the value it means; null when nothing says so.</summary>
public sealed record ImportLookWord(string Field, string Word, string? Value, int Rows);
