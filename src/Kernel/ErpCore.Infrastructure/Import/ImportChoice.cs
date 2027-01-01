using System.Globalization;
using ErpCore.SharedKernel;

namespace ErpCore.Infrastructure.Import;

/// <summary>
/// What a person said about a file that is not in it (ERPCO-960): which field a column is, which columns are not loaded, and what a word
/// of a choice means; and, for a file with a title (ERPCO-995), which row holds the column names and whether its total rows are loaded.
/// It comes with the request, so the file is never changed. A column that is not named here is read by its header.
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

    /// <summary>The row that holds the column names, counted from 1; null when nobody said.</summary>
    public int? HeaderRow { get; private init; }

    /// <summary>Whether the rows that look like totals are loaded all the same.</summary>
    public bool KeepsTotals { get; private init; }

    /// <summary>Whether something here was not said with this file but remembered from an earlier one (ERPCO-996).</summary>
    public bool Remembers { get; private init; }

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

    /// <summary>This choice with what is remembered for columns, counted from 0, and words that nothing was said about.</summary>
    internal ImportChoice With(IReadOnlyDictionary<int, string> columns, IReadOnlyList<(string Field, string Word, string Value)> words) =>
        columns.Count == 0 && words.Count == 0
            ? this
            : new ImportChoice(
                _columns.Concat(columns).ToDictionary(),
                _words.Concat(words.Select(word => KeyValuePair.Create((word.Field, word.Word), (word.Value, word.Word)))).ToDictionary())
            {
                HeaderRow = HeaderRow,
                KeepsTotals = KeepsTotals,
                Remembers = true,
            };

    /// <summary>
    /// Reads the query of a request: <paramref name="columns"/> is <c>1:code,2:name,5:-</c> with the columns counted from 1, and each of
    /// <paramref name="words"/> is <c>field:value:word</c>, where the word is all that is left and may hold a colon.
    /// <paramref name="headerRow"/> and <paramref name="keepTotals"/> are <c>3</c> and <c>true</c>.
    /// </summary>
    public static Result<ImportChoice> Parse(
        string? columns, IReadOnlyCollection<string>? words, string? headerRow = null, string? keepTotals = null)
    {
        int? header = null;
        if (!string.IsNullOrEmpty(headerRow))
        {
            if (!int.TryParse(headerRow, NumberStyles.None, CultureInfo.InvariantCulture, out var row) || row is < 1 or > ImportTable.FirstRows)
            {
                return Invalid($"`headerRow` is the number of the row with the column names, from 1 to {ImportTable.FirstRows}.");
            }

            header = row;
        }

        if (keepTotals is not (null or "" or "true" or "false"))
        {
            return Invalid("`keepTotals` is true or false.");
        }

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

        return Result.Success(chosen.Count == 0 && said.Count == 0 && header is null && keepTotals != "true"
            ? None
            : new ImportChoice(chosen, said) { HeaderRow = header, KeepsTotals = keepTotals == "true" });
    }

    public static Error Refusal(string message) => new("metadata.import_choice_invalid", message);

    private static Result<ImportChoice> Invalid(string message) => Result.Failure<ImportChoice>(Refusal(message));
}
