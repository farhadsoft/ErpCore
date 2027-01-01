namespace ErpCore.Infrastructure.Import;

/// <summary>
/// What a header most likely is where its name does not settle it (ERPCO-996): an old program's "Artikul" is often its code, and a price
/// is with VAT or without. A look proposes it and a person confirms; a check or a load never reads a column by it.
/// </summary>
public static class ImportSuggestion
{
    public const string Problem = "suggested";

    /// <summary>
    /// The matches with what is proposed for the columns nobody chose. <paramref name="propose"/> gets the header and the field it is read
    /// as. A field another column already is, is not proposed; where two columns could be the same field, neither is chosen for the person.
    /// </summary>
    public static IReadOnlyList<ImportMatch> Of(
        IReadOnlyList<ImportMatch> matches, ImportChoice choice, Func<string, string?, string?> propose)
    {
        ArgumentNullException.ThrowIfNull(matches);
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(propose);
        var taken = matches.Select(match => match.Bound).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var proposed = matches
            .Where(match => choice.Column(match.Index) is null
                && match.Header.Text.Length > 0
                && (match.Bound is not null || match.Problem == "unknown"))
            .Select(match => (match.Index, Field: propose(match.Header.Text, match.Bound)))
            .Where(column => column.Field is not null && !taken.Contains(column.Field))
            .ToDictionary(column => column.Index, column => column.Field!);
        return
        [
            .. matches.Select(match => !proposed.TryGetValue(match.Index, out var field) ? match
                : proposed.Values.Count(other => other == field) == 1 ? match with { Field = field, Problem = Problem }
                : match.Bound is not null ? match
                : match with { Field = null, Problem = "ambiguous" }),
        ];
    }

    /// <summary>The matches as they are once the person agrees, to count what the file would load.</summary>
    public static IReadOnlyList<ImportMatch> Agreed(IReadOnlyList<ImportMatch> matches)
    {
        ArgumentNullException.ThrowIfNull(matches);
        return [.. matches.Select(match => match.Problem == Problem ? match with { Problem = null } : match)];
    }
}
