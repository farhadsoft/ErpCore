using System.Data.Common;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Numbering.Contracts;

/// <summary>Issues gapless document numbers such as <c>FV/2026/0001</c>.</summary>
public interface INumberSeriesService
{
    /// <summary>
    /// Returns the next number of a series for the current tenant. Runs on the caller's open <paramref name="transaction"/> (the one
    /// that saves the document) and never commits or rolls it back, so a failed save releases the number again and leaves no gap.
    /// A series that does not exist for the current tenant and year is an expected failure, reported as the error code
    /// <c>numbering.series_not_found</c>; it consumes no number and leaves the transaction untouched.
    /// So is a year outside 2000 to 9999: <c>numbering.year_invalid</c>.
    /// </summary>
    Task<Result<string>> NextAsync(string seriesCode, int year, DbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Creates the series (<c>last_value</c> 0) for the current tenant and <paramref name="year"/> when it does not exist yet, so the
    /// first document of a kind needs no manual setup. Runs on the caller's open <paramref name="transaction"/> exactly like
    /// <see cref="NextAsync"/>: it joins that transaction and never begins, commits or rolls it back, so the series appears and
    /// disappears with the document that needed it. An existing series is left untouched, including its stored prefix.
    /// Invalid input is an expected failure: <c>numbering.series_code_invalid</c>, <c>numbering.prefix_invalid</c> or
    /// <c>numbering.year_invalid</c>.
    /// </summary>
    Task<Result> EnsureAsync(string seriesCode, string prefix, int year, DbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// <see cref="EnsureAsync"/> for a series whose first numbers were given before its counter existed: a missing series is created
    /// with <paramref name="lastNumber"/> as given already, so the next number is one above it. An existing series is left untouched,
    /// whatever <paramref name="lastNumber"/> says: a counter never moves back and is never raised from outside. The caller reads
    /// <paramref name="lastNumber"/> from its own documents, on this same transaction.
    /// </summary>
    Task<Result> EnsureAfterAsync(
        string seriesCode,
        string prefix,
        int year,
        long lastNumber,
        DbTransaction transaction,
        CancellationToken cancellationToken);
}
