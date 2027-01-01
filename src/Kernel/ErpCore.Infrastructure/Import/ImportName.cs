using ErpCore.SharedKernel;

namespace ErpCore.Infrastructure.Import;

/// <summary>A name with its labels: a field, or one option of an enum.</summary>
public sealed record ImportName(string Name, IReadOnlyDictionary<string, string> Labels)
{
    /// <summary>
    /// What other programs usually call it. Read after everything the definition says, so a company's own label always wins, and never
    /// written into a template.
    /// </summary>
    public IReadOnlyList<string> Others { get; init; } = [];

    public string Label(string language) =>
        Labels.GetValueOrDefault(language) is { Length: > 0 } label ? label : Labels.GetValueOrDefault("en") is { Length: > 0 } english ? english : Name;

    /// <summary>
    /// What <paramref name="text"/> names: the exact name first, then a name without regard to case, then a label, then
    /// what other programs call it. More than one answer means the text does not say which.
    /// </summary>
    public static IReadOnlyList<string> Find(string text, IReadOnlyList<ImportName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (names.Any(name => name.Name == text))
        {
            return [text];
        }

        var folded = ImportText.Fold(text);
        string[] byName = [.. names.Where(name => ImportText.Fold(name.Name) == folded).Select(name => name.Name)];
        if (byName.Length > 0)
        {
            return byName;
        }

        string[] byLabel = [.. names.Where(name => name.Labels.Values.Any(label => ImportText.Fold(label) == folded)).Select(name => name.Name)];
        return byLabel.Length > 0 ? byLabel : [.. names.Where(name => IsOneOf(text, name.Others)).Select(name => name.Name)];
    }

    /// <summary>Whether the text is one of the words, without regard to case or to the dot of a shortened word.</summary>
    public static bool IsOneOf(string text, IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(words);
        var folded = WithoutDot(text);
        return folded.Length > 0 && words.Any(word => WithoutDot(word) == folded);
    }

    private static string WithoutDot(string text) => ImportText.Fold(text).TrimEnd('.');
}

/// <summary>One wrong header: its column (null when the column is not there), what it says, the field it means, and what is wrong.</summary>
public sealed record ImportHeaderProblem(int? Column, string? Header, string? Field, string Problem)
{
    /// <summary>The problem of a column that was matched and cannot be loaded as it is.</summary>
    public static ImportHeaderProblem Of(ImportMatch match)
    {
        ArgumentNullException.ThrowIfNull(match);
        return new(match.Index + 1, match.Header.IsEmpty ? null : match.Header.Text, match.Field, match.Problem ?? string.Empty);
    }

    /// <summary>The refusal of a file whose column names are wrong; it names every wrong header at once.</summary>
    public static Error Refusal(IReadOnlyList<ImportHeaderProblem> problems, int headerRow = 1) => new(
        "metadata.import_header_invalid",
        $"The column names in row {headerRow} are not right: "
            + string.Join("; ", problems.Select(problem => $"'{problem.Header ?? problem.Field}' is {problem.Problem}")) + ".",
        Extensions: new Dictionary<string, object?> { ["columns"] = problems });
}
