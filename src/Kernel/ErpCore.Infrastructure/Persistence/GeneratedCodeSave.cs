using System.Data.Common;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace ErpCore.Infrastructure.Persistence;

/// <summary>
/// Saves a new catalog record whose code the company's rule gives (GH #771). The number and the record are one transaction, so a save
/// that fails releases the number.
/// </summary>
public static class GeneratedCodeSave
{
    private const string Savepoint = "catalog_code";

    private const int MaxRetries = 3;

    /// <summary>
    /// Takes a code with <paramref name="assign"/>, builds the record with it and saves it. When somebody typed that same code and
    /// committed it first, <paramref name="codeTaken"/> recognizes the refused insert and the next code is tried, three times at most.
    /// A lock not granted in time, by the counter or by the unique index, is <c>numbering.series_busy</c>. A failure to get a code names
    /// the field <c>/code</c>: typing one is the way past it. Everything <paramref name="assign"/> needs from another connection is read
    /// before this call, because the counter stays locked until the commit.
    /// </summary>
    public static Task<Result<TEntity>> AddWithGeneratedCodeAsync<TEntity>(
        this DbContext db,
        Func<DbTransaction, CancellationToken, Task<Result<string>>> assign,
        Func<string, Result<TEntity>> create,
        Func<DbUpdateException, bool> codeTaken,
        CancellationToken cancellationToken)
        where TEntity : class =>
        db.AddWithGeneratedCodeAsync(assign, create, codeTaken, commit: null, cancellationToken);

    /// <summary>
    /// The same, for a record saved with an event: <paramref name="commit"/> runs after the record's successful save, in place of the
    /// commit, and must commit the transaction. A retry for a taken code therefore never leaves a message behind.
    /// </summary>
    public static async Task<Result<TEntity>> AddWithGeneratedCodeAsync<TEntity>(
        this DbContext db,
        Func<DbTransaction, CancellationToken, Task<Result<string>>> assign,
        Func<string, Result<TEntity>> create,
        Func<DbUpdateException, bool> codeTaken,
        Func<TEntity, CancellationToken, Task>? commit,
        CancellationToken cancellationToken)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(assign);
        ArgumentNullException.ThrowIfNull(create);
        ArgumentNullException.ThrowIfNull(codeTaken);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            for (var retry = 0; retry <= MaxRetries; retry++)
            {
                var code = await assign(transaction.GetDbTransaction(), cancellationToken).ConfigureAwait(false);
                if (code.IsFailure)
                {
                    return Result.Failure<TEntity>(OnCode(code.Error!));
                }

                var created = create(code.Value);
                if (created.IsFailure)
                {
                    return created;
                }

                await transaction.CreateSavepointAsync(Savepoint, cancellationToken).ConfigureAwait(false);
                var entry = db.Add(created.Value);
                try
                {
                    await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    await (commit is null
                        ? transaction.CommitAsync(cancellationToken)
                        : commit(created.Value, cancellationToken)).ConfigureAwait(false);
                    return created;
                }
                catch (DbUpdateException exception) when (codeTaken(exception))
                {
                    // The refused record must leave the context, or the next save would insert it again.
                    await transaction.RollbackToSavepointAsync(Savepoint, cancellationToken).ConfigureAwait(false);
                    entry.State = EntityState.Detached;
                }
            }

            return Result.Failure<TEntity>(Busy());
        }
        catch (Exception exception) when (LockNotGranted(exception))
        {
            db.ChangeTracker.Clear();
            return Result.Failure<TEntity>(Busy());
        }
    }

    // EF wraps the refused insert, and Npgsql wraps that again because it counts a lock timeout as transient.
    private static bool LockNotGranted(Exception exception)
    {
        for (var inner = exception; inner is not null; inner = inner.InnerException)
        {
            if (inner is PostgresException { SqlState: PostgresErrorCodes.LockNotAvailable })
            {
                return true;
            }
        }

        return false;
    }

    private static Error Busy() =>
        OnCode(new Error("numbering.series_busy", "Another save is taking a code of this catalog; try again."));

    private static Error OnCode(Error error) =>
        error with { Fields = new Dictionary<string, IReadOnlyList<string>> { ["/code"] = [error.Message] } };
}
