using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Import;
using ErpCore.Infrastructure.Records;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Metadata.Application.Import;

/// <summary>
/// The fields of an entity as columns of a file, and the header that names them: by field name, by the field's label in any language
/// the definition has, or by what other programs usually call it. The template takes its headers from the same matching, so a header it writes always comes back as its field.
/// </summary>
internal sealed class ImportFields
{
    private readonly IReadOnlyList<ImportName> _names;

    private readonly ImportProfile _profile;

    public ImportFields(JsonObject definition, ImportProfile profile)
    {
        _profile = profile;
        All =
        [
            .. (definition["fields"]?.AsArray().OfType<JsonObject>() ?? [])
                .Where(field => field["archived"]?.GetValue<bool>() != true)
                .Select(field => new ImportField(field, Supported(field, profile), profile.TextOnly.Contains(NameOf(field)), profile.ChoiceWords.GetValueOrDefault(NameOf(field)))),
        ];
        _names = [.. All.Select(field => new ImportName(field.Name, field.Labels) { Others = profile.ColumnWords.GetValueOrDefault(field.Name) ?? [] })];
    }

    /// <summary>Every field in force, in the definition's order, the ones a file cannot carry included.</summary>
    public IReadOnlyList<ImportField> All { get; }

    public IEnumerable<ImportField> Loadable => All.Where(candidate => candidate.IsSupported);

    /// <summary>A row must carry it: the record needs it and the module does not fill it in.</summary>
    public bool RowNeeds(ImportField field) => field.IsRequired && !_profile.Defaulted.Contains(field.Name);

    /// <summary>The header of a field's column in the template: its label, unless that would not be read back as this field.</summary>
    public string HeaderOf(ImportField field, string language)
    {
        var label = field.Label(language);
        return ImportTemplateWriter.KeepsHeader(label) && ImportName.Find(label, _names) is [var only] && only == field.Name
            ? label
            : field.Name;
    }

    /// <summary>What a person has to give: what a row needs, and a choice the company has set no default for.</summary>
    public bool IsNeeded(ImportField field, IReadOnlyList<RecordFieldChoice> choices) =>
        RowNeeds(field) || (field.IsRequired && choices.Count > 0 && !choices.Any(choice => choice.IsDefault));

    /// <summary>The field of every column, wrong ones included, by what was said about it and then by its header.</summary>
    public IReadOnlyList<ImportMatch> Match(IReadOnlyList<ImportCell> header, ImportChoice choice, int width = 0) =>
        ImportMatch.Of(
            header,
            width,
            choice,
            cell =>
            {
                var found = cell.Text.Length == 0 ? [] : ImportName.Find(cell.Text, _names);
                return found.Count switch
                {
                    0 => (null, "unknown"),
                    > 1 => (null, "ambiguous"),
                    _ => (found[0], ProblemOf(found[0])),
                };
            },
            ProblemOf);

    /// <summary>The refusal of the words that are given a value their field does not have, every one named; null when there is none.</summary>
    public Error? WordProblem(ImportChoice choice)
    {
        string[] wrong =
        [
            .. choice.Words
                .Where(word => !All.Any(field => field.Name == word.Field && field.Options.Any(option => option.Name == word.Value)))
                .Select(word => $"{word.Field}:{word.Value}:{word.Word}"),
        ];
        return wrong.Length == 0
            ? null
            : ImportChoice.Refusal($"These words are given a value that is none of their field's choices: {string.Join(", ", wrong)}. Choose a value from the list.");
    }

    /// <summary>
    /// The field of every column, or a refusal that names every header that is wrong: a column that is guessed or dropped would load
    /// a file that says something else. A column without a header is left null; a row that has a value there is refused for it.
    /// </summary>
    public Result<IReadOnlyList<ImportField?>> Bind(IReadOnlyList<ImportCell> header, ImportChoice? choice = null, int width = 0)
    {
        choice ??= ImportChoice.None;
        if (WordProblem(choice) is { } wrong)
        {
            return Result.Failure<IReadOnlyList<ImportField?>>(wrong);
        }

        var matches = Match(header, choice, width);
        List<ImportField?> columns = [.. matches.Select(match => All.FirstOrDefault(field => field.Name == match.Bound))];
        List<ImportHeaderProblem> problems = [.. matches
            .Where(match => match.Problem is not null)
            .Select(match => ImportHeaderProblem.Of(match))];

        // A column that was refused above is already named, so it is not also reported as missing.
        problems.AddRange(All
            .Where(field => RowNeeds(field) && !columns.Contains(field) && problems.All(problem => problem.Field != field.Name))
            .Select(field => new ImportHeaderProblem(null, null, field.Name, field.IsSupported ? "missing" : "unsupported")));

        return problems.Count == 0
            ? Result.Success<IReadOnlyList<ImportField?>>(columns)
            : Result.Failure<IReadOnlyList<ImportField?>>(ImportHeaderProblem.Refusal(problems));
    }

    private string? ProblemOf(string name) =>
        All.FirstOrDefault(field => field.Name == name) is not { } field ? "unknown" : field.IsSupported ? null : "unsupported";

    private static string NameOf(JsonObject field) => field["name"]!.GetValue<string>();

    private static bool Supported(JsonObject field, ImportProfile profile) =>
        field["type"]!.GetValue<string>() != "reference"
        && (field["hidden"]?.GetValue<bool>() != true || NameOf(field) == profile.Folder)
        && !profile.Unsupported.Contains(NameOf(field));
}

/// <summary>One field of the definition, read once.</summary>
internal sealed class ImportField(
    JsonObject field,
    bool supported,
    bool textOnly,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? choiceWords = null)
{
    public string Name { get; } = field["name"]!.GetValue<string>();

    public string Type { get; } = field["type"]!.GetValue<string>();

    public bool IsRequired { get; } = field["required"]?.GetValue<bool>() == true;

    public bool IsSupported { get; } = supported;

    public bool IsTextOnly { get; } = textOnly;

    public int? MaxLength { get; } = RecordSchemaBuilder.Fragment(field)["maxLength"]?.GetValue<int>();

    public IReadOnlyDictionary<string, string> Labels { get; } = LabelsOf(field);

    /// <summary>The values an enum field takes, with their labels.</summary>
    public IReadOnlyList<ImportName> Options { get; } =
        [.. (field["options"]?.AsArray().OfType<JsonObject>() ?? []).Select(option => OptionOf(option, choiceWords))];

    public string Label(string language) => new ImportName(Name, Labels).Label(language);

    private static ImportName OptionOf(JsonObject option, IReadOnlyDictionary<string, IReadOnlyList<string>>? words)
    {
        var value = option["value"]!.GetValue<string>();
        return new ImportName(value, LabelsOf(option)) { Others = words?.GetValueOrDefault(value) ?? [] };
    }

    private static Dictionary<string, string> LabelsOf(JsonObject node) =>
        (node["label"] as JsonObject ?? [])
            .Where(label => label.Value is JsonValue)
            .ToDictionary(label => label.Key, label => label.Value!.GetValue<string>().Trim(), StringComparer.Ordinal);
}
