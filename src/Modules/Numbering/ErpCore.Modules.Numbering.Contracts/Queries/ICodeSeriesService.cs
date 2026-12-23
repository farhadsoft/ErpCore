using System.Data.Common;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Numbering.Contracts;

/// <summary>
/// Gives catalog records a code such as <c>P-00001</c> when nobody typed one. Only the series <c>PRODUCT</c> and <c>WAREHOUSE</c> exist;
/// any other code, a legal document series above all, is refused with <c>numbering.series_code_not_allowed</c>. The owning module passes
/// its built-in <c>fallback</c> format, which applies until the company saves its own.
/// <para>
/// The two callbacks run the owning module's own queries, so Numbering never reads another schema. They see the current company only, and
/// on an assignment they run on the caller's open transaction. <c>highestTyped</c> receives the stem (the prefix, and <c>yyyy-</c> after it
/// when the format has a year part) and returns the highest number among the codes that are the stem followed by 1 to 9 digits, or 0.
/// The stem is literal text, never a pattern: <c>_</c> and <c>.</c> are allowed in it. <c>isTaken</c> says whether a code already exists.
/// </para>
/// </summary>
public interface ICodeSeriesService
{
    /// <summary>The company's format, or <paramref name="fallback"/> with version 0 when it saved none.</summary>
    Task<Result<SeriesFormat>> GetFormatAsync(string seriesCode, SeriesFormat fallback, CancellationToken cancellationToken);

    /// <summary>
    /// Saves the company's format in a transaction of its own, together with its audit entry. It affects new codes only: existing codes
    /// stay and the count goes on. <paramref name="expectedVersion"/> is the version the caller read (0 for none); any other is
    /// <c>numbering.format_stale</c>. The version inside <paramref name="format"/> is ignored. Invalid input is
    /// <c>numbering.prefix_invalid</c>, <c>numbering.digits_invalid</c> or <c>numbering.start_invalid</c>, with the field named.
    /// </summary>
    Task<Result<SeriesFormat>> SetFormatAsync(string seriesCode, SeriesFormat format, int expectedVersion, CancellationToken cancellationToken);

    /// <summary>
    /// The code <see cref="AssignAsync"/> would give now, found by the same steps, for display. It takes no lock, writes nothing and
    /// reserves nothing: two people can see the same preview. A disabled format is <c>numbering.code_series_disabled</c>, and no free code
    /// is <c>catalog.code_series_exhausted</c>.
    /// </summary>
    Task<Result<string>> PreviewAsync(
        string seriesCode,
        SeriesFormat fallback,
        DateOnly day,
        Func<string, CancellationToken, Task<long>> highestTyped,
        Func<string, CancellationToken, Task<bool>> isTaken,
        CancellationToken cancellationToken);

    /// <summary>
    /// Takes the next free code. Runs on the caller's open <paramref name="transaction"/> (the one that saves the record) and never
    /// begins, commits or rolls it back, so a failed save releases the number. It sets <c>lock_timeout</c> to 5 seconds for the rest of
    /// that transaction; a wait that takes longer is <c>numbering.series_busy</c>, after which the transaction can only be rolled back.
    /// The count starts after the highest typed code and skips typed codes; when no free one is found it is
    /// <c>catalog.code_series_exhausted</c>. A disabled format is <c>numbering.code_series_disabled</c>. After any failure the caller
    /// rolls back.
    /// </summary>
    Task<Result<string>> AssignAsync(
        string seriesCode,
        SeriesFormat fallback,
        DateOnly day,
        Func<string, CancellationToken, Task<long>> highestTyped,
        Func<string, CancellationToken, Task<bool>> isTaken,
        DbTransaction transaction,
        CancellationToken cancellationToken);
}
