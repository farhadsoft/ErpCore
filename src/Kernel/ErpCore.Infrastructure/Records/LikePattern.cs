using System.Text;

namespace ErpCore.Infrastructure.Records;

/// <summary>
/// A LIKE pattern that matches a value literally: <c>\</c>, <c>%</c> and <c>_</c> are escaped before the value is wrapped in
/// wildcards, so a search for <c>50%_\</c> finds that text and nothing else. The query adds <c>ESCAPE '\'</c>.
/// </summary>
public static class LikePattern
{
    // Decision 179: a name is also found when it is typed without the letters of Azerbaijani. The two strings pair up letter by
    // letter, and the same pairs fold the typed text here and the column in the database: the two must never differ.
    internal const string SearchFrom = "ıİIƏəŞşÇçÖöÜüĞğ";
    internal const string SearchTo = "iiieessccoouugg";

    /// <summary>
    /// The SQL that folds <paramref name="column"/> for a search, for a stored generated column. It composes the letters first, so a
    /// name typed as a letter and a separate accent is the same name.
    /// </summary>
    public static string SearchSql(string column) => $"lower(translate(normalize({column}), '{SearchFrom}', '{SearchTo}'))";

    /// <summary>
    /// The same fold for a query that folds as it reads. Text of plain letters and digits alone, as every document number is, skips the
    /// composing and the fifteen pairs, which cost most of a search over a large table. The one pair that starts from a plain letter
    /// stays: where the database's language is Turkish or Azerbaijani, <c>lower('I')</c> is "ı". A stored column keeps
    /// <see cref="SearchSql"/>, the expression its migration wrote.
    /// </summary>
    public static string FoldSql(string column) =>
        $"CASE WHEN octet_length({column}) = length({column}) THEN lower(translate({column}, 'I', 'i')) ELSE {SearchSql(column)} END";

    /// <summary>
    /// The pattern for a column folded by <see cref="Folded"/> or <see cref="SearchSql"/>: the typed text folded the same way, then
    /// matched literally. The query uses <c>LIKE</c>, both sides being in lower case already.
    /// </summary>
    public static string ContainsSearch(string value) => Contains(FoldSearch(value));

    /// <summary>
    /// The words of a typed text, folded. A search finds a name that holds every one of them, in any order, so "sement 50" finds
    /// "Sement M400 50 kq" (decision 221). A blank text is its own one word, so it does not match everything.
    /// </summary>
    public static string[] SearchWords(string value)
    {
        var folded = FoldSearch(value);
        string[] words = [.. folded.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal)];
        return words.Length == 0 ? [folded] : words;
    }

    /// <summary>
    /// One pattern for each word of <see cref="SearchWords"/>: a folded column matches the typed text when it is <c>LIKE ALL</c> of
    /// them. PostgreSQL's own escape character is <c>\</c>, so <c>LIKE ALL</c>, which takes no <c>ESCAPE</c>, reads them literally.
    /// </summary>
    public static string[] ContainsWords(string value) => [.. SearchWords(value).Select(Contains)];

    /// <summary>Whether a text in memory holds every word of <see cref="SearchWords"/>.</summary>
    public static bool HasWords(string text, IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(words);
        var folded = FoldSearch(text);
        return words.All(word => folded.Contains(word, StringComparison.Ordinal));
    }

    /// <summary>The typed text as <see cref="SearchSql"/> folds a column, for comparing two texts here.</summary>
    public static string SearchKey(string value) => FoldSearch(value);

    /// <summary><see cref="FoldSql"/> inside a LINQ query: <c>LikePattern.Folded(party.Name)</c>. It has no meaning outside one.</summary>
    public static string Folded(string column) =>
        throw new InvalidOperationException("LikePattern.Folded is translated to SQL and only runs inside a query.");

    /// <summary>The text as a search compares it: for a list that is already in memory, both sides go through this.</summary>
    public static string FoldSearch(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var folded = new StringBuilder(Compose(value));
        for (var i = 0; i < SearchFrom.Length; i++)
        {
            folded.Replace(SearchFrom[i], SearchTo[i]);
        }

        return folded.ToString().ToLowerInvariant();
    }

    // Text that is not valid Unicode cannot be composed; it is searched as it came, and finds nothing, rather than failing.
    private static string Compose(string value)
    {
        try
        {
            return value.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            return value;
        }
    }

    public static string Contains(string value) =>
        "%" + value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal) + "%";
}
