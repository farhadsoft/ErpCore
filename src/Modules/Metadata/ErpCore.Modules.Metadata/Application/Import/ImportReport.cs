using System.Text.Json.Serialization;
using ErpCore.Infrastructure.Import;
using ErpCore.Infrastructure.Records;

namespace ErpCore.Modules.Metadata.Application.Import;

/// <summary>
/// What a file would do, or did: every row with its outcome, and the paths of the folders the load would make, or made.
/// </summary>
internal sealed record ImportReport(bool Applied, IReadOnlyList<ImportRowReport> Rows, IReadOnlyList<string> NewGroups)
{
    /// <summary>The row the column names were read from.</summary>
    public int HeaderRow { get; init; } = 1;

    /// <summary>The total rows of the file that were not loaded.</summary>
    public IReadOnlyList<ImportTotalRow> Totals { get; init; } = [];

    /// <summary>Whether a column or word was read as the company chose it for an earlier file.</summary>
    public bool Remembered { get; init; }

    /// <summary>How many rows had each outcome; the outcomes of a preview and of an apply differ.</summary>
    public IReadOnlyDictionary<string, int> Counts { get; } = CountsOf(
        Rows,
        Applied
            ? [ImportOutcomes.Created, ImportOutcomes.RoleAdded, ImportOutcomes.Skipped, ImportOutcomes.Failed]
            : [ImportOutcomes.New, ImportOutcomes.Role, ImportOutcomes.Existing, ImportOutcomes.Invalid]);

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

    /// <summary>The company has the party as the other of customer and supplier: a load makes it both.</summary>
    public const string Role = "role";

    public const string Existing = "existing";

    public const string Invalid = "invalid";

    public const string Created = "created";

    public const string RoleAdded = "roleAdded";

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

    /// <summary>The name on the card that gets a role, which may differ from the one in the file.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ExistingName { get; init; }

    /// <summary>How many further rows of the file are the same party and are not listed; left out when there are none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Repeats { get; init; }

    /// <summary>The kind a new record of the row gets, given in the file or not; left out where the company has the record.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Kind { get; init; }
}

/// <summary>
/// One problem: the field and the column it belongs to (null when it belongs to neither), its code and its text, the broken rules as a
/// record form gets them, and the other rows it is about. A cell that is none of its field's choices comes back as <c>Typed</c>, with the
/// values that are allowed (decision 174). An amount that can be read two ways comes back as <c>Typed</c>, with what to write instead
/// in <c>Meant</c> (decision 217). A tax ID with too few digits comes back as <c>Typed</c>, with how many there must be in <c>Needs</c>,
/// and a party of the other role with the row's name and phone as <c>Card</c> (decision 225). A tax ID with two names in the
/// file comes back as <c>Typed</c>, with the names in <c>Meant</c> (decision 226).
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
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Allowed = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Meant = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Needs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object? Card = null);
