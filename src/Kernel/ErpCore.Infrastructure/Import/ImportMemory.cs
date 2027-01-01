using System.Security.Cryptography;
using System.Text;

namespace ErpCore.Infrastructure.Import;

/// <summary>
/// Where the company's choices about the files of other programs are kept (ERPCO-996), one memory per kind of file. It is the company's,
/// not the person's: a colleague loads the next file of the same program.
/// </summary>
public interface IImportMemory
{
    Task<ImportMemory> ReadAsync(string kind, CancellationToken cancellationToken);

    /// <summary>Keeps each choice in place of the one before it for the same text.</summary>
    Task SaveAsync(string kind, IReadOnlyList<ImportRemembered> choices, CancellationToken cancellationToken);
}

/// <summary>
/// One choice: what a column with this header is, where <paramref name="Field"/> is empty, or what this word of that field means.
/// The value may be <see cref="ImportChoice.NotLoaded"/> for a column.
/// </summary>
/// <param name="Field">The field whose word it is; empty for a column.</param>
/// <param name="Mark">The column name or the word as <see cref="MarkOf"/> gives it.</param>
/// <param name="Value">What it is.</param>
public sealed record ImportRemembered(string Field, string Mark, string Value)
{
    /// <summary>
    /// What is kept of a column name or a word: a fingerprint of its folded text, never the text (ERPCO-1056). A row of data picked as
    /// the header row would otherwise leave its names and addresses in the company's memory.
    /// </summary>
    public static string MarkOf(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(ImportText.Fold(text))));
}

/// <summary>The files whose choices are kept apart: the same header may be another field in another kind of file.</summary>
public static class ImportKinds
{
    public const string Prices = "prices";

    public const string OpeningStock = "openingStock";

    public const string CustomerDebts = "customerDebts";

    public const string SupplierDebts = "supplierDebts";
}

/// <summary>
/// What the company chose for the columns and words of one kind of file before. A choice sent with the request always wins, and a
/// remembered one that this file or this caller cannot use is passed over, so the column is read by its header as if nothing were known.
/// </summary>
public sealed class ImportMemory
{
    /// <summary>The longest text that is remembered; a longer one is no column name or word.</summary>
    public const int MaxText = 100;

    private readonly Dictionary<(string Field, string Mark), string> _values;

    public ImportMemory(IEnumerable<ImportRemembered> choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        _values = choices.ToDictionary(choice => (choice.Field, choice.Mark), choice => choice.Value);
    }

    public static ImportMemory Empty { get; } = new([]);

    /// <summary>Whether a column with this header was chosen before, so the cell looks like a column name.</summary>
    public bool KnowsColumn(ImportCell cell) => Column(cell) is not null;

    /// <summary>
    /// The choice for this file: what was said, and for the rest what is remembered. A header that is in the file twice says nothing
    /// about either column. A remembered field gives way to a column whose own header names it, and to one a person chose for it.
    /// </summary>
    /// <param name="sheet">The file.</param>
    /// <param name="said">What came with the request.</param>
    /// <param name="byHeader">What a header says by itself.</param>
    /// <param name="takesField">Whether this caller's file may have a column of the field.</param>
    /// <param name="takesWord">Whether the field has the value.</param>
    public ImportChoice Complete(
        ImportSheet sheet,
        ImportChoice said,
        Func<ImportCell, string?> byHeader,
        Func<string, bool> takesField,
        Func<string, string, bool>? takesWord = null)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(said);
        ArgumentNullException.ThrowIfNull(byHeader);
        ArgumentNullException.ThrowIfNull(takesField);
        if (_values.Count == 0)
        {
            return said;
        }

        var remembered = new Dictionary<int, string>();
        foreach (var (index, cell) in Unique(sheet.Header))
        {
            if (said.Column(index) is null && Column(cell) is { } value && (value == ImportChoice.NotLoaded || takesField(value)))
            {
                remembered.Add(index, value);
            }
        }

        var taken = Enumerable.Range(0, sheet.Header.Count)
            .Where(index => !remembered.ContainsKey(index))
            .Select(index => said.Column(index) ?? (sheet.Header[index].IsEmpty ? null : byHeader(sheet.Header[index])))
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        var columns = remembered
            .Where(column => column.Value == ImportChoice.NotLoaded
                || (!taken.Contains(column.Value) && remembered.Values.Count(value => value == column.Value) == 1))
            .ToDictionary();

        var words = new List<(string Field, string Word, string Value)>();
        if (takesWord is not null && _values.Keys.Any(key => key.Field.Length > 0))
        {
            // The memory holds no texts, so the words to read by it come from this file.
            var written = sheet.Rows.SelectMany(row => row.Cells)
                .Select(cell => ImportText.Fold(cell.Text))
                .Distinct(StringComparer.Ordinal)
                .ToDictionary(ImportRemembered.MarkOf, StringComparer.Ordinal);
            foreach (var ((field, mark), value) in _values)
            {
                if (field.Length > 0 && written.TryGetValue(mark, out var word) && takesWord(field, value) && said.Word(field, word) is null)
                {
                    words.Add((field, word, value));
                }
            }
        }

        return said.With(columns, words);
    }

    /// <summary>
    /// What is new in the choices of a request and worth keeping: not what the header says by itself, and not a header that starts with
    /// something other than a letter, which may be a figure of a wrongly picked row.
    /// </summary>
    /// <param name="sheet">The file.</param>
    /// <param name="said">What came with the request, not completed.</param>
    /// <param name="byHeader">What a header says by itself.</param>
    /// <param name="takesField">Whether this caller's file may have a column of the field.</param>
    /// <param name="keepsHidden">
    /// The caller does not see every field: a remembered one they cannot choose stays, and a column they leave out is not remembered,
    /// since it may be the one they are not shown.
    /// </param>
    public IReadOnlyList<ImportRemembered> New(
        ImportSheet sheet,
        ImportChoice said,
        Func<ImportCell, string?> byHeader,
        Func<string, bool> takesField,
        bool keepsHidden = false)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(said);
        ArgumentNullException.ThrowIfNull(byHeader);
        ArgumentNullException.ThrowIfNull(takesField);
        var found = new List<ImportRemembered>();
        foreach (var (index, cell) in Unique(sheet.Header))
        {
            if (said.Column(index) is not { } value || !IsKept(cell.Text))
            {
                continue;
            }

            var before = Column(cell);
            var hidden = keepsHidden
                && (value == ImportChoice.NotLoaded || (before is not null && before != ImportChoice.NotLoaded && !takesField(before)));
            if (!hidden && (before is null ? byHeader(cell) != value : before != value))
            {
                found.Add(new ImportRemembered(string.Empty, ImportRemembered.MarkOf(cell.Text), value));
            }
        }

        found.AddRange(said.Words
            .Where(word => IsKept(word.Word))
            .Select(word => new ImportRemembered(word.Field, ImportRemembered.MarkOf(word.Word), word.Value))
            .Where(word => _values.GetValueOrDefault((word.Field, word.Mark)) != word.Value));
        return found;
    }

    private string? Column(ImportCell cell) =>
        cell.Text.Length == 0 ? null : _values.GetValueOrDefault((string.Empty, ImportRemembered.MarkOf(cell.Text)));

    private static bool IsKept(string text) => text.Trim() is { Length: > 0 and <= MaxText } trimmed && char.IsLetter(trimmed[0]);

    private static IEnumerable<(int Index, ImportCell Cell)> Unique(IReadOnlyList<ImportCell> header) =>
        header.Index()
            .Where(column => column.Item.Text.Length > 0)
            .GroupBy(column => ImportText.Fold(column.Item.Text), StringComparer.Ordinal)
            .Where(same => same.Count() == 1)
            .Select(same => same.Single());
}
