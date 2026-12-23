using System.Data.Common;
using System.Globalization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Numbering.Contracts;
using ErpCore.Modules.Numbering.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SeriesFormat = ErpCore.Modules.Numbering.Contracts.SeriesFormat;
using StoredFormat = ErpCore.Modules.Numbering.Domain.SeriesFormat;

namespace ErpCore.Modules.Numbering.Infrastructure;

/// <summary>
/// Catalog codes from the same counter table as the document numbers. <see cref="AssignAsync"/> works on the caller's transaction with
/// the row lock an UPDATE takes, like <c>NumberSeriesService</c>; the format is edited through this module's own context, so the audit
/// interceptor records it. Row-level security restricts every statement to the current company.
/// </summary>
internal sealed class CodeSeriesService(NumberingDbContext db, ITenantContext tenant, IClock clock) : ICodeSeriesService
{
    private const string LockTimeoutSql = "SET LOCAL lock_timeout = '5s'";

    private const string FormatSql = """
        SELECT prefix, digits, year_part, start_value, enabled, version
        FROM numbering.series_formats
        WHERE code = @code
        """;

    private const string CounterExistsSql = "SELECT EXISTS (SELECT 1 FROM numbering.number_series WHERE code = @code AND year = @year)";

    // The counter keeps the series code in its prefix column: the column may not be empty, a catalog prefix may, and the prefix a code
    // is written with comes from the format. The rest is as in NumberSeriesService.EnsureAsync.
    private const string CreateCounterSql = """
        INSERT INTO numbering.number_series (id, tenant_id, code, prefix, year, last_value)
        VALUES (@id, current_setting('app.tenant_id')::uuid, @code, @code, @year, @last)
        ON CONFLICT (tenant_id, code, year) DO NOTHING
        """;

    private const string NextValueSql = """
        UPDATE numbering.number_series
        SET last_value = GREATEST(last_value + 1, @start)
        WHERE code = @code AND year = @year
        RETURNING last_value
        """;

    private const string MoveCounterSql = """
        UPDATE numbering.number_series
        SET last_value = GREATEST(last_value, @seed)
        WHERE code = @code AND year = @year
        """;

    // Legal document series (FV, KOR, the stock documents) are gapless and belong to INumberSeriesService.
    private static readonly string[] AllowedSeries = ["PRODUCT", "WAREHOUSE"];

    /// <summary>How many more numbers are tried once the count has moved past the typed codes; a test lowers it.</summary>
    internal int MaxFurtherTries { get; init; } = 20;

    public async Task<Result<SeriesFormat>> GetFormatAsync(string seriesCode, SeriesFormat fallback, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fallback);
        if (NotAllowed(seriesCode) is { } refused)
        {
            return Result.Failure<SeriesFormat>(refused);
        }

        var stored = await db.SeriesFormats.AsNoTracking().SingleOrDefaultAsync(format => format.Code == seriesCode, cancellationToken);
        return Result.Success(stored is null ? fallback with { Version = 0 } : ToContract(stored));
    }

    public async Task<Result<SeriesFormat>> SetFormatAsync(
        string seriesCode,
        SeriesFormat format,
        int expectedVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(format);
        if (NotAllowed(seriesCode) is { } refused)
        {
            return Result.Failure<SeriesFormat>(refused);
        }

        var prefix = CodeFormatRules.NormalizePrefix(format.Prefix);
        if ((prefix.Error ?? CodeFormatRules.ValidateDigits(format.Digits) ?? CodeFormatRules.ValidateStart(format.StartValue)) is { } invalid)
        {
            return Result.Failure<SeriesFormat>(invalid);
        }

        var stored = await db.SeriesFormats.SingleOrDefaultAsync(row => row.Code == seriesCode, cancellationToken);
        if ((stored?.Version ?? 0) != expectedVersion)
        {
            return Stale();
        }

        if (stored is null)
        {
            var tenantId = tenant.Current ?? throw new InvalidOperationException("A code format belongs to a company, and none is set.");
            stored = new StoredFormat(tenantId, seriesCode);
            db.SeriesFormats.Add(stored);
        }

        stored.Change(prefix.Value, format.Digits, format.YearPart, format.StartValue, format.Enabled, clock.UtcNow, tenant.UserId);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return Stale();
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another request saved the company's first format in the meantime.
            db.ChangeTracker.Clear();
            return Stale();
        }

        return Result.Success(ToContract(stored));
    }

    public async Task<Result<string>> PreviewAsync(
        string seriesCode,
        SeriesFormat fallback,
        DateOnly day,
        Func<string, CancellationToken, Task<long>> highestTyped,
        Func<string, CancellationToken, Task<bool>> isTaken,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(highestTyped);
        ArgumentNullException.ThrowIfNull(isTaken);
        var read = await GetFormatAsync(seriesCode, fallback, cancellationToken);
        if (read.IsFailure)
        {
            return Result.Failure<string>(read.Error!);
        }

        var format = read.Value;
        if (Unusable(format, day) is { } unusable)
        {
            return Result.Failure<string>(unusable);
        }

        var year = CounterYear(format, day);
        var last = await db.NumberSeries.AsNoTracking()
            .Where(series => series.Code == seriesCode && series.Year == year)
            .Select(series => (long?)series.LastValue)
            .SingleOrDefaultAsync(cancellationToken);
        var stem = CodeFormatRules.Stem(format.Prefix, format.YearPart, day.Year);

        // The steps of AssignCoreAsync without its writes: typed codes count when there is no counter yet, and after that only once the
        // next code turns out to be taken.
        var next = last is { } given
            ? Math.Max(given + 1, format.StartValue)
            : Math.Max(format.StartValue - 1, await TypedAsync()) + 1;
        var code = CodeFormatRules.Render(stem, format.Digits, next);
        if (!await isTaken(code, cancellationToken))
        {
            return Result.Success(code);
        }

        next = Math.Max(next, await TypedAsync());
        for (var attempt = 0; attempt < MaxFurtherTries; attempt++)
        {
            next++;
            code = CodeFormatRules.Render(stem, format.Digits, next);
            if (!await isTaken(code, cancellationToken))
            {
                return Result.Success(code);
            }
        }

        return Exhausted();

        async Task<long> TypedAsync() => CodeFormatRules.CapTyped(await highestTyped(stem, cancellationToken), format.Digits);
    }

    public async Task<Result<string>> AssignAsync(
        string seriesCode,
        SeriesFormat fallback,
        DateOnly day,
        Func<string, CancellationToken, Task<long>> highestTyped,
        Func<string, CancellationToken, Task<bool>> isTaken,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fallback);
        ArgumentNullException.ThrowIfNull(highestTyped);
        ArgumentNullException.ThrowIfNull(isTaken);
        ArgumentNullException.ThrowIfNull(transaction);
        if (NotAllowed(seriesCode) is { } refused)
        {
            return Result.Failure<string>(refused);
        }

        try
        {
            return await AssignCoreAsync(seriesCode, fallback, day, highestTyped, isTaken, transaction, cancellationToken);
        }
        catch (DbException exception) when (exception.SqlState == PostgresErrorCodes.LockNotAvailable)
        {
            return Result.Failure<string>(new Error(
                "numbering.series_busy",
                "Another save is taking a code of this catalog; try again."));
        }
    }

    private async Task<Result<string>> AssignCoreAsync(
        string seriesCode,
        SeriesFormat fallback,
        DateOnly day,
        Func<string, CancellationToken, Task<long>> highestTyped,
        Func<string, CancellationToken, Task<bool>> isTaken,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var format = await ReadFormatAsync(seriesCode, transaction, cancellationToken) ?? fallback;
        if (Unusable(format, day) is { } unusable)
        {
            return Result.Failure<string>(unusable);
        }

        var year = CounterYear(format, day);
        var stem = CodeFormatRules.Stem(format.Prefix, format.YearPart, day.Year);

        // Before the insert: the first save of a company can already wait there, on another first save.
        await ExecuteAsync(transaction, LockTimeoutSql, cancellationToken);
        if (!await CounterExistsAsync(seriesCode, year, transaction, cancellationToken))
        {
            var typed = CodeFormatRules.CapTyped(await highestTyped(stem, cancellationToken), format.Digits);
            await ExecuteAsync(
                transaction,
                CreateCounterSql,
                cancellationToken,
                ("id", Guid.CreateVersion7()),
                ("code", seriesCode),
                ("year", year),
                ("last", Math.Max(format.StartValue - 1, typed)));
        }

        var code = await NextAsync();
        if (!await isTaken(code, cancellationToken))
        {
            return Result.Success(code);
        }

        // Codes were typed after the counter was created. One jump passes all of them, instead of one try for each.
        var highest = CodeFormatRules.CapTyped(await highestTyped(stem, cancellationToken), format.Digits);
        await ExecuteAsync(transaction, MoveCounterSql, cancellationToken, ("seed", highest), ("code", seriesCode), ("year", year));
        for (var attempt = 0; attempt < MaxFurtherTries; attempt++)
        {
            code = await NextAsync();
            if (!await isTaken(code, cancellationToken))
            {
                return Result.Success(code);
            }
        }

        return Exhausted();

        async Task<string> NextAsync()
        {
            await using var command = Command(
                transaction,
                NextValueSql,
                ("start", format.StartValue),
                ("code", seriesCode),
                ("year", year));
            var value = await command.ExecuteScalarAsync(cancellationToken)
                ?? throw new InvalidOperationException($"The counter of the series '{seriesCode}' is not visible in this transaction.");
            return CodeFormatRules.Render(stem, format.Digits, (long)value);
        }
    }

    private static async Task<SeriesFormat?> ReadFormatAsync(string seriesCode, DbTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = Command(transaction, FormatSql, ("code", seriesCode));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new SeriesFormat(
                reader.GetString(0),
                reader.GetInt16(1),
                reader.GetInt16(2) == 1,
                reader.GetInt64(3),
                reader.GetBoolean(4),
                reader.GetInt32(5))
            : null;
    }

    private static async Task<bool> CounterExistsAsync(string seriesCode, int year, DbTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = Command(transaction, CounterExistsSql, ("code", seriesCode), ("year", year));
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private static async Task ExecuteAsync(
        DbTransaction transaction,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        await using var command = Command(transaction, sql, parameters);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static DbCommand Command(DbTransaction transaction, string sql, params (string Name, object Value)[] parameters)
    {
        var connection = transaction.Connection
            ?? throw new ArgumentException("The transaction is not attached to a connection.", nameof(transaction));
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }

        return command;
    }

    private static int CounterYear(SeriesFormat format, DateOnly day) => format.YearPart ? day.Year : CodeFormatRules.NoYear;

    private static Error? Unusable(SeriesFormat format, DateOnly day)
    {
        if (!format.Enabled)
        {
            return new Error("numbering.code_series_disabled", "Codes are not given automatically here; type a code.");
        }

        return format.YearPart && day.Year < 2000
            ? new Error("numbering.year_invalid", "A series year is between 2000 and 9999.")
            : null;
    }

    private static Error? NotAllowed(string seriesCode) =>
        AllowedSeries.Contains(seriesCode, StringComparer.Ordinal)
            ? null
            : new Error(
                "numbering.series_code_not_allowed",
                string.Create(CultureInfo.InvariantCulture, $"'{seriesCode}' is not a catalog code series."));

    private static Result<SeriesFormat> Stale() => Result.Failure<SeriesFormat>(new Error(
        "numbering.format_stale",
        "The code format was changed by someone else; reload and try again."));

    private static Result<string> Exhausted() => Result.Failure<string>(new Error(
        "catalog.code_series_exhausted",
        "The next codes of this catalog are all taken; raise the start number or the number of digits."));

    private static SeriesFormat ToContract(StoredFormat stored) =>
        new(stored.Prefix, stored.Digits, stored.YearPart, stored.StartValue, stored.Enabled, stored.Version);
}
