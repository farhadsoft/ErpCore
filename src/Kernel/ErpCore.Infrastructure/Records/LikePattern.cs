namespace ErpCore.Infrastructure.Records;

/// <summary>
/// A LIKE pattern that matches a value literally: <c>\</c>, <c>%</c> and <c>_</c> are escaped before the value is wrapped in
/// wildcards, so a search for <c>50%_\</c> finds that text and nothing else. The query adds <c>ESCAPE '\'</c>.
/// </summary>
public static class LikePattern
{
    /// <summary>
    /// Folds the Azerbaijani dotless ı and dotted İ to i, as <c>RecordSql.Matches</c> does: the database pairs I with
    /// i, never with ı, so a search folds both the text and the column before an <c>ILIKE</c>. A query folds a column with
    /// <c>column.Replace("ı", "i").Replace("İ", "i")</c>, which EF translates to SQL <c>replace</c>.
    /// </summary>
    public static string Fold(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Replace('ı', 'i').Replace('İ', 'i');
    }

    /// <summary>The <see cref="Contains"/> pattern of the <see cref="Fold">folded</see> text.</summary>
    public static string ContainsFolded(string value) => Contains(Fold(value));

    public static string Contains(string value) =>
        "%" + value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal) + "%";
}
