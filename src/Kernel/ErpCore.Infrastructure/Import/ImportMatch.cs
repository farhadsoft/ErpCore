namespace ErpCore.Infrastructure.Import;

/// <summary>
/// One column of a file and the field it is. <see cref="Problem"/> says why it cannot be loaded as it is; the field may be known all the
/// same. A column a person left out has neither.
/// </summary>
public sealed record ImportMatch(int Index, ImportCell Header, string? Field, string? Problem, bool IsLeftOut = false)
{
    /// <summary>The field the column's cells are read into; null when they are not.</summary>
    public string? Bound => Problem is null ? Field : null;

    /// <summary>
    /// Gives every column its field: what the person said first, then what its header says. <paramref name="byHeader"/> answers for a
    /// header that is not empty and <paramref name="problemOf"/> for a field that was chosen. A field that was chosen for a column is
    /// repeated in one whose header says it, wherever that one stands; otherwise the later of two columns is repeated. A column without a header is there up to <paramref name="width"/>, so it can be chosen or left out too.
    /// </summary>
    public static IReadOnlyList<ImportMatch> Of(
        IReadOnlyList<ImportCell> header,
        int width,
        ImportChoice choice,
        Func<ImportCell, (string? Field, string? Problem)> byHeader,
        Func<string, string?> problemOf)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(byHeader);
        ArgumentNullException.ThrowIfNull(problemOf);
        var matches = new List<ImportMatch>();
        var taken = new HashSet<string?>(StringComparer.Ordinal);
        var said = Enumerable.Range(0, Math.Max(header.Count, width)).Select(choice.Column).ToHashSet(StringComparer.Ordinal);
        for (var index = 0; index < Math.Max(header.Count, width); index++)
        {
            var cell = index < header.Count ? header[index] : ImportCell.Empty;
            var chosen = choice.Column(index);
            if (chosen == ImportChoice.NotLoaded || (chosen is null && cell.IsEmpty))
            {
                matches.Add(new ImportMatch(index, cell, null, null, IsLeftOut: chosen is not null));
                continue;
            }

            var (field, problem) = chosen is null ? byHeader(cell) : (chosen, problemOf(chosen));
            if (problem is null && ((chosen is null && said.Contains(field)) || !taken.Add(field)))
            {
                problem = "repeated";
            }

            matches.Add(new ImportMatch(index, cell, field, problem));
        }

        return matches;
    }

    /// <summary>How many columns the widest row of the file has.</summary>
    public static int WidthOf(ImportSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        return Math.Max(sheet.Header.Count, sheet.Rows.Select(row => row.Cells.Count).DefaultIfEmpty().Max());
    }
}
