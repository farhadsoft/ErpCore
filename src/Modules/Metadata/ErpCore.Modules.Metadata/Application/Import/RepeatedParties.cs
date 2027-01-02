using ErpCore.Infrastructure.Import;
using ErpCore.Infrastructure.Records;

namespace ErpCore.Modules.Metadata.Application.Import;

/// <summary>
/// What a row of a list of documents is beside the others: the index of the row that stands for its party (its own for most rows), the
/// rows with its tax ID and another name, and the rows it cannot be told apart from.
/// </summary>
internal sealed record RepeatedParty(int First, IReadOnlyList<int> OtherNames, IReadOnlyList<int> Unclear);

/// <summary>
/// Finds the party behind each row of a file that has a row per document (decision 226). Rows with one tax ID are one party, and so are
/// rows without one that have the same name and phone; such a row beside one with a tax ID is that party, unless two tax IDs fit it.
/// </summary>
internal static class RepeatedParties
{
    public static IReadOnlyList<RepeatedParty> Find(IReadOnlyList<(string? TaxId, string? Name)> rows, IReadOnlyList<RecordMatch> matches)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(matches);
        var names = rows.Select(row => row.Name is null ? null : ImportText.Fold(row.Name)).ToList();
        var firsts = rows.Select((row, index) => row.TaxId is null ? index : FirstOf(index, SameTaxId(index))).ToList();
        return [.. rows.Select((row, index) => row.TaxId is null ? WithoutTaxId(index) : WithTaxId(index))];

        IEnumerable<int> SameTaxId(int index) => matches[index].SameRows.Where(other => rows[other].TaxId is not null);

        RepeatedParty WithTaxId(int index) => new(
            firsts[index],
            names[index] is null ? [] : [.. SameTaxId(index).Where(other => names[other] is not null && names[other] != names[index])],
            []);

        RepeatedParty WithoutTaxId(int index)
        {
            var same = matches[index].SameRows;
            int[] parties = [.. SameTaxId(index).Select(other => firsts[other]).Distinct()];
            return parties.Length switch
            {
                0 => new(FirstOf(index, same), [], []),
                1 when IsSameRecord(index, parties[0]) => new(parties[0], [], []),
                _ => new(index, [], [.. SameTaxId(index)]),
            };
        }

        // The company may have one of the two and not the other: then the row's debt would still find nobody, or somebody else.
        bool IsSameRecord(int index, int first) =>
            matches[index].Existing?.Id == matches[first].Existing?.Id
            && (matches[first].Joins is not { } joins || ImportText.Fold(joins.Name) == names[index]);
    }

    private static int FirstOf(int index, IEnumerable<int> others) => others.Prepend(index).Min();
}
