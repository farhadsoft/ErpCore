using System.Data;
using System.Data.Common;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ErpCore.Infrastructure.Idempotency;

/// <summary>
/// The module's key table, read and written through the module's own context, on the one connection the command runs on too.
/// A key row is written once and already holds its answer: by the command itself, inside its own transaction
/// (<see cref="IIdempotencyRecorder"/>), or by <see cref="RememberAsync"/> for a refusal that wrote nothing. The unique index on
/// <c>(tenant_id, key, endpoint)</c> is the guard against a second execution: two requests that both found the key free cannot both
/// commit, and the loser's command rolls back with its key row. The session lock (<see cref="IIdempotencyLock"/>) only turns a repeat
/// that arrives while the first still runs into an immediate <c>idempotency.in_progress</c>. A process that dies drops its lock with
/// its backend, and its key row committed with its command or not at all, so a crash leaves no stuck key and no second execution.
/// </summary>
internal sealed class IdempotencyStore<TContext>(
    TContext db,
    ITenantContext tenant,
    IClock clock,
    IIdempotencyLock locks,
    ILogger<IdempotencyFilter> logger,
    string module) : IIdempotencyStore
    where TContext : DbContext, IIdempotencyDbContext
{
    public DbContext Context => db;

    public async Task<IdempotencyHold> HoldAsync(string key, string endpoint, CancellationToken cancellationToken)
    {
        // A request with no company has no key table to write: the endpoints that accept a key are all company commands.
        if (tenant.Current is not { } tenantId)
        {
            return IdempotencyHold.Unkeyed;
        }

        // Opened here and closed by the hold, so the lock, the key read and the command's transaction share one session.
        await db.Database.OpenConnectionAsync(cancellationToken);
        var hold = new IdempotencyHold(IdempotencyOutcome.Proceed, tenantId, tenant.UserId, key, endpoint, ReleaseAsync);
        try
        {
            // The try-lock never waits, so it takes no token: a cancellation observed after the server granted the lock would leave
            // Locked false, skip the unlock, and send the connection back to the pool still holding the key.
            hold.Locked = await locks.TryAcquireAsync(db.Database.GetDbConnection(), module, Resource(hold), CancellationToken.None);
            if (!hold.Locked)
            {
                hold.Outcome = IdempotencyOutcome.InProgress;
                return hold;
            }

            var row = await RowOf(hold).SingleOrDefaultAsync(cancellationToken);
            if (row is null)
            {
                return hold;
            }

            if (row.Body is not { } body || row.Status is not { } status)
            {
                // A claim an earlier version wrote: its command may have committed without recording an answer, so it answers in
                // progress for good — a repeat must never pay twice — until an operator clears the row.
                hold.Outcome = IdempotencyOutcome.InProgress;
                return hold;
            }

            if (!row.IsExpired(clock.UtcNow))
            {
                hold.Outcome = IdempotencyOutcome.Replay;
                hold.Answer = AnswerFor(hold, row.UserId, status, body);
                return hold;
            }

            // The answer has outlived the key: the client no longer means that request, so the command runs again under this lock.
            await db.IdempotencyKeys.Where(entry => entry.Id == row.Id).ExecuteDeleteAsync(cancellationToken);
            return hold;
        }
        catch
        {
            await hold.DisposeAsync();
            throw;
        }
    }

    public async Task<bool> RememberAsync(IdempotencyHold hold, int status, string body)
    {
        // A refusal is stored only when it provably committed nothing: the command's transaction is over and nothing it tracked is
        // waiting, or this save would commit what the refusal left.
        if (db.Database.CurrentTransaction is not null || db.ChangeTracker.HasChanges())
        {
            IdempotencyLog.NotRemembered(logger, hold.Endpoint, status);
            return true;
        }

        db.IdempotencyKeys.Add(
            IdempotencyEntry.Answered(hold.TenantId, hold.UserId, hold.Key, hold.Endpoint, status, body, clock.UtcNow));
        try
        {
            // The command has answered: storing that answer is not the client's to cancel.
            await db.SaveChangesAsync(CancellationToken.None);
            return true;
        }
        catch (DbUpdateException exception) when (IsKeyConflict(exception))
        {
            // Another request of the key committed while this one ran (possible only without the lock): its answer is the key's.
            db.ChangeTracker.Clear();
            return false;
        }
    }

    public async Task<IdempotencyAnswer?> WinnerAsync(IdempotencyHold hold)
    {
        var row = await RowOf(hold).SingleOrDefaultAsync(CancellationToken.None);
        return row is { Body: { } body, Status: { } status } ? AnswerFor(hold, row.UserId, status, body) : null;
    }

    public bool IsKeyConflict(Exception exception)
    {
        for (var inner = exception; inner is not null; inner = inner.InnerException)
        {
            if (inner is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } unique
                && unique.ConstraintName == KeyIndex())
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The one place a stored body leaves a row: it goes to the row's own user only.</summary>
    private static IdempotencyAnswer AnswerFor(IdempotencyHold hold, Guid? rowUserId, int status, string body) =>
        IsCallers(rowUserId, hold.UserId) ? new IdempotencyAnswer(status, body) : IdempotencyAnswer.Foreign;

    /// <summary>
    /// Whether a row's answer is the caller's. A row that names no user was written before rows did, and replays as it did then; a
    /// caller with no user gets no answer of a row that names one.
    /// </summary>
    internal static bool IsCallers(Guid? rowUserId, Guid? callerUserId) => rowUserId is null || rowUserId == callerUserId;

    /// <summary>The unique index on <c>(tenant_id, key, endpoint)</c>, named as the module mapped it.</summary>
    private string? KeyIndex() =>
        db.Model.FindEntityType(typeof(IdempotencyEntry))!.GetIndexes().Single(index => index.IsUnique).GetDatabaseName();

    private IQueryable<IdempotencyEntry> RowOf(IdempotencyHold hold)
    {
        var (tenantId, key, endpoint) = (hold.TenantId, hold.Key, hold.Endpoint);
        return db.IdempotencyKeys.AsNoTracking().Where(row => row.TenantId == tenantId && row.Key == key && row.Endpoint == endpoint);
    }

    private static string Resource(IdempotencyHold hold) => IdempotencyLock.Resource(hold.TenantId, hold.Endpoint, hold.Key);

    /// <summary>
    /// Gives the lock back on the session that took it, then closes the connection the hold opened. The unlock never throws: the
    /// release runs while the command's own exception may be propagating, and must not replace it.
    /// </summary>
    private async ValueTask ReleaseAsync(IdempotencyHold hold)
    {
        var connection = db.Database.GetDbConnection();
        try
        {
            if (hold.Locked && connection.State == ConnectionState.Open)
            {
                await UnlockAsync(hold, connection);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private async Task UnlockAsync(IdempotencyHold hold, DbConnection connection)
    {
        try
        {
            // The pool's reset is not the release: Npgsql sends it lazily, with the next user's first command.
            if (!await locks.ReleaseAsync(connection, module, Resource(hold)))
            {
                IdempotencyLog.NotHeld(logger, hold.Endpoint);
            }
        }
        catch (Exception exception) when (connection.State == ConnectionState.Open)
        {
            // The session is alive and may still hold the lock (an aborted transaction refuses the unlock, for one), so it must not go
            // back to the pool. Clearing the pool discards every connection of it on return, this one included, and the lock ends
            // with its backend; the pool opens new connections on demand.
            IdempotencyLog.ReleaseRefused(logger, exception, hold.Endpoint);
            NpgsqlConnection.ClearPool((NpgsqlConnection) connection);
        }
        catch (Exception exception)
        {
            // The connection broke under the command: its backend is gone, and the lock went with it.
            IdempotencyLog.ReleaseFailed(logger, exception, hold.Endpoint);
        }
    }
}

/// <summary>The idempotency filter's log lines.</summary>
internal static partial class IdempotencyLog
{
    [LoggerMessage(Level = LogLevel.Error, Message = "{Endpoint} answered {Status} without recording its key in the command's transaction; the answer is stored after the command, outside its transaction.")]
    public static partial void Unrecorded(ILogger logger, string endpoint, int status);

    [LoggerMessage(Level = LogLevel.Error, Message = "{Endpoint} refused with {Status} while its context still held a transaction or changes; the refusal is not remembered.")]
    public static partial void NotRemembered(ILogger logger, string endpoint, int status);

    [LoggerMessage(Level = LogLevel.Error, Message = "The idempotency lock of {Endpoint} was not held by the session that releases it.")]
    public static partial void NotHeld(ILogger logger, string endpoint);

    [LoggerMessage(Level = LogLevel.Error, Message = "The idempotency lock of {Endpoint} was not released on an open connection; the connection pool is cleared so the session ends with its lock.")]
    public static partial void ReleaseRefused(ILogger logger, Exception exception, string endpoint);

    [LoggerMessage(Level = LogLevel.Debug, Message = "The idempotency lock of {Endpoint} was not released: the connection is gone, and the lock with its backend.")]
    public static partial void ReleaseFailed(ILogger logger, Exception exception, string endpoint);
}

/// <summary>
/// Deletes one module's expired keys on the timer <see cref="IdempotencySweepService"/> runs. The key tables are row-level secured
/// and the sweep has no company, so it calls the module's <c>SECURITY DEFINER</c> function (<see cref="IdempotencySql"/>) on the
/// runtime connection; the host never needs the owner connection for it.
/// </summary>
internal sealed class IdempotencySweeper(string schema, string? runtimeConnectionString) : IExpiredIdempotencySweeper
{
    /// <summary>The runtime connection string the sweep opens, with the process's pool cap applied.</summary>
    public string? ConnectionString => runtimeConnectionString;

    public async Task<IdempotencySweepResult> SweepAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(runtimeConnectionString))
        {
            return new IdempotencySweepResult(0, 0);
        }

        await using var connection = new Npgsql.NpgsqlConnection(runtimeConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new Npgsql.NpgsqlCommand($"SELECT deleted, stuck FROM {IdempotencySql.Function(schema)}", connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return new IdempotencySweepResult((int) reader.GetInt64(0), (int) reader.GetInt64(1));
    }
}
