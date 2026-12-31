using System.Text.Json.Serialization;
using ErpCore.Infrastructure.Records;

namespace ErpCore.Modules.Metadata.Application.Import;

/// <summary>
/// What a file would do, or did: every row with its outcome, and the paths of the folders the load would make, or made.
/// </summary>
internal sealed record ImportReport(bool Applied, IReadOnlyList<ImportRowReport> Rows, IReadOnlyList<string> NewGroups)
{
    /// <summary>How many rows had each outcome; the outcomes of a preview and of an apply differ.</summary>
    public IReadOnlyDictionary<string, int> Counts { get; } = CountsOf(
        Rows,
        Applied
            ? [ImportOutcomes.Created, ImportOutcomes.Skipped, ImportOutcomes.Failed]
            : [ImportOutcomes.New, ImportOutcomes.Existing, ImportOutcomes.Invalid]);

    private static Dictionary<string, int> CountsOf(IReadOnlyList<ImportRowReport> rows, string[] outcomes)
    {
        var counts = outcomes.ToDictionary(outcome => outcome, outcome => rows.Count(row => row.Outcome == outcome), StringComparer.Ordinal);
        counts["total"] = rows.Count;
        return counts;
    }
}

internal static class ImportOutcomes
{
    public const string New = "new";

    public const string Existing = "existing";

    public const string Invalid = "invalid";

    public const string Created = "created";

    /// <summary>The company already has the record, so nothing was saved.</summary>
    public const string Skipped = "skipped";

    public const string Failed = "failed";
}

/// <summary>
/// One row: its number in the file, the name and key it carries, the record it matches, and what is wrong with it. It holds personal
/// data, so it goes to the caller and nowhere else.
/// </summary>
internal sealed record ImportRowReport(
    int Number,
    string Outcome,
    string? Name,
    string? Key,
    ExistingRecord? Existing,
    IReadOnlyList<ImportRowError> Errors)
{
    /// <summary>What to look at in a row that may be loaded all the same.</summary>
    public IReadOnlyList<ImportRowError> Warnings { get; init; } = [];
}

/// <summary>
/// One problem: the field and the column it belongs to (null when it belongs to neither), its code and its text, the broken rules as a
/// record form gets them, and the other rows it is about. A cell that is none of its field's choices comes back as <c>Typed</c>, with the
/// values that are allowed (decision 174).
/// </summary>
internal sealed record ImportRowError(
    string? Field,
    int? Column,
    string Code,
    string Message,
    object? Rules = null,
    IReadOnlyList<int>? Rows = null,
    object? Products = null,
    object? Total = null,
    object? Article = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Typed = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Allowed = null);
