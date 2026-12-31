using System.Globalization;
using ErpCore.SharedKernel;

namespace ErpCore.Infrastructure.Import;

/// <summary>
/// What a person said about a file that is not in it (ERPCO-960): which field a column is, which columns are not loaded, and what a word
/// of a choice means. It comes with the request, so the file is never changed. A column that is not named here is read by its header.
/// </summary>
public sealed class ImportChoice
{
    /// <summary>What a column that is not loaded is given instead of a field.</summary>
    public const string NotLoaded = "-";

    /// <summary>How many words one request may explain, and how many a look at the file lists.</summary>
    public const int MaxWords = 50;

    private const int MaxColumns = 100;

    private const int MaxNameLength = 100;

    private readonly IReadOnlyDictionary<int, string> _columns;

    private readonly IReadOnlyDictionary<(string Field, string Word), (string Value, string Word)> _words;

    private ImportChoice(
        IReadOnlyDictionary<int, string> columns, IReadOnlyDictionary<(string Field, string Word), (string Value, string Word)> words)
    {
        _columns = columns;
        _words = words;
    }

    /// <summary>Nothing was said: every column is read by its header.</summary>
    public static ImportChoice None { get; } =
        new(new Dictionary<int, string>(), new Dictionary<(string Field, string Word), (string Value, string Word)>());

    /// <summary>What was said for a column, counted from 0: a field, <see cref="NotLoaded"/>, or null for nothing.</summary>
    public string? Column(int index) => _columns.GetValueOrDefault(index);

    /// <summary>The value a word of a field's choice was said to mean; null when nothing was said.</summary>
    public string? Word(string field, string text) => _words.GetValueOrDefault((field, ImportText.Fold(text))).Value;

    /// <summary>Every word that was explained, by its field, with its value and as it was written.</summary>
    public IEnumerable<(string Field, string Value, string Word)> Words =>
        _words.Select(word => (word.Key.Field, word.Value.Value, word.Value.Word));

    /// <summary>
    /// Reads the query of a request: <paramref name="columns"/> is <c>1:code,2:name,5:-</c> with the columns counted from 1, and each of
    /// <paramref name="words"/> is <c>field:value:word</c>, where the word is all that is left and may hold a colon.
    /// </summary>
    public static Result<ImportChoice> Parse(string? columns, IReadOnlyCollection<string>? words)
    {
        var chosen = new Dictionary<int, string>();
        foreach (var part in string.IsNullOrEmpty(columns) ? [] : columns.Split(','))
        {
            var colon = part.IndexOf(':', StringComparison.Ordinal);
            if (colon < 1
                || !int.TryParse(part.AsSpan(0, colon), NumberStyles.None, CultureInfo.InvariantCulture, out var column)
                || column is < 1 or > MaxColumns
                || part.Length - colon - 1 is < 1 or > MaxNameLength
                || !chosen.TryAdd(column - 1, part[(colon + 1)..]))
            {
                return Invalid("`columns` is a list like 1:code,2:name,5:- with every column once.");
            }
        }

        if (words is { Count: > MaxWords })
        {
            return Invalid($"At most {MaxWords} words can be explained in one request.");
        }

        var said = new Dictionary<(string Field, string Word), (string Value, string Word)>();
        foreach (var word in words ?? [])
        {
            var parts = word.Split(':', 3);
            if (parts.Length < 3
                || parts.Any(string.IsNullOrWhiteSpace)
                || parts.Any(part => part.Length > MaxNameLength)
                || !said.TryAdd((parts[0], ImportText.Fold(parts[2])), (parts[1], parts[2])))
            {
                return Invalid("`word` is field:value:word, like unit:C62:pcs, with every word once.");
            }
        }

        return Result.Success(chosen.Count == 0 && said.Count == 0 ? None : new ImportChoice(chosen, said));
    }

    public static Error Refusal(string message) => new("metadata.import_choice_invalid", message);

    private static Result<ImportChoice> Invalid(string message) => Result.Failure<ImportChoice>(Refusal(message));
}
