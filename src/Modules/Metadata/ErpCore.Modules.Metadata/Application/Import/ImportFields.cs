using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Import;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Metadata.Application.Import;

/// <summary>
/// The fields of an entity as columns of a file, and the header that names them: by field name, or by the field's label in any language
/// the definition has. The template takes its headers from the same matching, so a header it writes always comes back as its field.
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
                .Select(field => new ImportField(field, Supported(field, profile), profile.TextOnly.Contains(NameOf(field)))),
        ];
        _names = [.. All.Select(field => new ImportName(field.Name, field.Labels))];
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

    /// <summary>
    /// The field of every column, or a refusal that names every header that is wrong: a column that is guessed or dropped would load
    /// a file that says something else. A column without a header is left null; a row that has a value there is refused for it.
    /// </summary>
    public Result<IReadOnlyList<ImportField?>> Bind(IReadOnlyList<ImportCell> header)
    {
        var columns = new List<ImportField?>();
        var problems = new List<ImportHeaderProblem>();
        for (var index = 0; index < header.Count; index++)
        {
            var cell = header[index];
            columns.Add(null);
            if (cell.IsEmpty)
            {
                continue;
            }

            var found = cell.Text.Length == 0 ? [] : ImportName.Find(cell.Text, _names);
            var field = found.Count == 1 ? All.Single(candidate => candidate.Name == found[0]) : null;
            var problem = found.Count switch
            {
                0 => "unknown",
                > 1 => "ambiguous",
                _ when !field!.IsSupported => "unsupported",
                _ when columns.Contains(field) => "repeated",
                _ => null,
            };

            if (problem is null)
            {
                columns[index] = field;
            }
            else
            {
                problems.Add(new ImportHeaderProblem(index + 1, cell.Text, field?.Name, problem));
            }
        }

        // A column that was refused above is already named, so it is not also reported as missing.
        problems.AddRange(All
            .Where(field => RowNeeds(field) && !columns.Contains(field) && problems.All(problem => problem.Field != field.Name))
            .Select(field => new ImportHeaderProblem(null, null, field.Name, field.IsSupported ? "missing" : "unsupported")));

        return problems.Count == 0
            ? Result.Success<IReadOnlyList<ImportField?>>(columns)
            : Result.Failure<IReadOnlyList<ImportField?>>(new Error(
                "metadata.import_header_invalid",
                "The column names in the first row are not right: "
                    + string.Join("; ", problems.Select(problem => $"'{problem.Header ?? problem.Field}' is {problem.Problem}")) + ".",
                Extensions: new Dictionary<string, object?> { ["columns"] = problems }));
    }

    private static string NameOf(JsonObject field) => field["name"]!.GetValue<string>();

    private static bool Supported(JsonObject field, ImportProfile profile) =>
        field["type"]!.GetValue<string>() != "reference"
        && field["hidden"]?.GetValue<bool>() != true
        && !profile.Unsupported.Contains(NameOf(field));
}

/// <summary>One wrong header: its column (null when the column is not there), what it says, the field it means, and what is wrong.</summary>
internal sealed record ImportHeaderProblem(int? Column, string? Header, string? Field, string Problem);

/// <summary>One field of the definition, read once.</summary>
internal sealed class ImportField(JsonObject field, bool supported, bool textOnly)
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
        [.. (field["options"]?.AsArray().OfType<JsonObject>() ?? []).Select(option => new ImportName(option["value"]!.GetValue<string>(), LabelsOf(option)))];

    public string Label(string language) => new ImportName(Name, Labels).Label(language);

    private static Dictionary<string, string> LabelsOf(JsonObject node) =>
        (node["label"] as JsonObject ?? [])
            .Where(label => label.Value is JsonValue)
            .ToDictionary(label => label.Key, label => label.Value!.GetValue<string>().Trim(), StringComparer.Ordinal);
}

/// <summary>A name with its labels: a field, or one option of an enum.</summary>
internal sealed record ImportName(string Name, IReadOnlyDictionary<string, string> Labels)
{
    public string Label(string language) =>
        Labels.GetValueOrDefault(language) is { Length: > 0 } label ? label : Labels.GetValueOrDefault("en") is { Length: > 0 } english ? english : Name;

    /// <summary>
    /// What <paramref name="text"/> names: the exact name first, then a name without regard to case, then a label. More than one answer
    /// means the text does not say which.
    /// </summary>
    public static IReadOnlyList<string> Find(string text, IReadOnlyList<ImportName> names)
    {
        if (names.Any(name => name.Name == text))
        {
            return [text];
        }

        var folded = ImportText.Fold(text);
        string[] byName = [.. names.Where(name => ImportText.Fold(name.Name) == folded).Select(name => name.Name)];
        return byName.Length > 0
            ? byName
            : [.. names.Where(name => name.Labels.Values.Any(label => ImportText.Fold(label) == folded)).Select(name => name.Name)];
    }
}
