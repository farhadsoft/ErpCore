using System.Data.Common;
using System.Globalization;
using ErpCore.Modules.Numbering.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Numbering.Application;

/// <summary>
/// Gapless numbers from a counter row. The UPDATE takes the row lock and keeps it until the caller's transaction ends, so concurrent
/// callers queue up, and a rollback (a failed document save) undoes the increment: no gaps, no duplicates. This class never begins,
/// commits or rolls back a transaction. Row-level security restricts the UPDATE to the current tenant's series.
/// </summary>
internal sealed class NumberSeriesService : INumberSeriesService
{
    private const string NextValueSql = """
        UPDATE numbering.number_series
        SET last_value = last_value + 1
        WHERE code = @code AND year = @year
        RETURNING prefix, last_value
        """;

    // tenant_id comes from the session setting, which is the value the policy's WITH CHECK compares against, so the insert can
    // never claim another tenant's series. ON CONFLICT makes concurrent first documents of a kind collapse into one row: the
    // loser inserts nothing and then takes the number from the winner's row.
    private const string EnsureSql = """
        INSERT INTO numbering.number_series (id, tenant_id, code, prefix, year, last_value)
        VALUES (@id, current_setting('app.tenant_id')::uuid, @code, @prefix, @year, @last)
        ON CONFLICT (tenant_id, code, year) DO NOTHING
        """;

    public async Task<Result<string>> NextAsync(string seriesCode, int year, DbTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(seriesCode);
        ArgumentNullException.ThrowIfNull(transaction);
        if (ValidateYear(year) is { } error)
        {
            return Result.Failure<string>(error);
        }

        var connection = transaction.Connection
            ?? throw new ArgumentException("The transaction is not attached to a connection.", nameof(transaction));

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = NextValueSql;
        AddParameter(command, "code", seriesCode);
        AddParameter(command, "year", year);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            // Row-level security hides other tenants' series, so this covers a series that is missing and one that is someone else's.
            return Result.Failure<string>(new Error(
                "numbering.series_not_found",
                string.Create(CultureInfo.InvariantCulture, $"No number series '{seriesCode}' exists for {year}.")));
        }

        return Result.Success(string.Create(CultureInfo.InvariantCulture, $"{reader.GetString(0)}/{year}/{reader.GetInt64(1):D4}"));
    }

    public Task<Result> EnsureAsync(string seriesCode, string prefix, int year, DbTransaction transaction, CancellationToken cancellationToken) =>
        EnsureAfterAsync(seriesCode, prefix, year, 0, transaction, cancellationToken);

    public async Task<Result> EnsureAfterAsync(
        string seriesCode,
        string prefix,
        int year,
        long lastNumber,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(lastNumber);
        ArgumentNullException.ThrowIfNull(transaction);
        if (Validate(seriesCode, prefix, year) is { } error)
        {
            return Result.Failure(error);
        }

        var connection = transaction.Connection
            ?? throw new ArgumentException("The transaction is not attached to a connection.", nameof(transaction));

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = EnsureSql;
        AddParameter(command, "id", Guid.CreateVersion7());
        AddParameter(command, "code", seriesCode);
        AddParameter(command, "prefix", prefix);
        AddParameter(command, "year", year);
        AddParameter(command, "last", lastNumber);

        // Zero rows affected means the series already existed; the stored prefix stays as it is, so renumbering a series is an
        // explicit data change, never a side effect of the next document.
        await command.ExecuteNonQueryAsync(cancellationToken);
        return Result.Success();
    }

    private static Error? Validate(string seriesCode, string prefix, int year)
    {
        if (seriesCode is null || seriesCode.Length is 0 or > 32 || !seriesCode.All(char.IsAsciiLetterUpper))
        {
            return new Error("numbering.series_code_invalid", "A series code is 1 to 32 uppercase letters (A-Z).");
        }

        if (prefix is null || prefix.Length is 0 or > 16 || prefix.Contains('/', StringComparison.Ordinal))
        {
            return new Error("numbering.prefix_invalid", "A prefix is 1 to 16 characters and must not contain '/'.");
        }

        return ValidateYear(year);
    }

    // Year 0 is the counter of a catalog code format without a year part (CodeSeriesService); a document number never comes from it.
    private static Error? ValidateYear(int year) =>
        year is < 2000 or > 9999
            ? new Error("numbering.year_invalid", "A series year is between 2000 and 9999.")
            : null;

    private static void AddParameter(DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}
