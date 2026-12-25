using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Infrastructure.Idempotency;

/// <summary>The module context that remembers keys: one table in the module's own schema.</summary>
public interface IIdempotencyDbContext
{
    DbSet<IdempotencyEntry> IdempotencyKeys { get; }
}

/// <summary>
/// Writes the answer of a keyed command into the command's own transaction. A command service calls it with the view it is about to
/// return, after its last refusal and before the save or flush that commits: the key row then commits or rolls back with the command,
/// so a process that dies after the commit leaves the answer behind instead of a key nobody can complete. Outside a keyed request (no
/// header, a message handler, an MCP tool) it does nothing.
/// </summary>
public interface IIdempotencyRecorder
{
    /// <summary>
    /// Adds the key row, holding the status and body the route answers <paramref name="view"/> with, to <paramref name="db"/>'s change
    /// tracker. <paramref name="db"/> must be the context the route's key lives in and <typeparamref name="TView"/> the view its answer
    /// takes; anything else is a wiring fault and throws, which rolls the command back.
    /// </summary>
    Task RecordAsync<TView>(IIdempotencyDbContext db, TView view);
}

/// <summary>One module's key table, as the filter uses it. The module registers it under its name, so a route names a string.</summary>
internal interface IIdempotencyStore
{
    /// <summary>The module context; the command runs on its connection, which the hold keeps open.</summary>
    DbContext Context { get; }

    /// <summary>
    /// Opens the context's connection and takes the key's session lock on it, then reads the key: a key whose command still runs is
    /// <see cref="IdempotencyOutcome.InProgress"/>, an answered key is <see cref="IdempotencyOutcome.Replay"/>, and a free one is
    /// <see cref="IdempotencyOutcome.Proceed"/>. Another user's answered key replays <see cref="IdempotencyAnswer.Foreign"/>, which
    /// carries nothing of theirs. An answer older than <see cref="IdempotencyEntry.Lifetime"/> is deleted first. Disposing
    /// the hold releases the lock and closes the connection.
    /// </summary>
    Task<IdempotencyHold> HoldAsync(string key, string endpoint, CancellationToken cancellationToken);

    /// <summary>
    /// Stores an answer the command did not record itself, outside its transaction: a refusal, or a success a wiring fault left
    /// unrecorded. Only when nothing is pending: an open transaction or tracked changes mean the refusal may have written something, and
    /// such an answer is logged and not stored. False when another request stored the key first: its answer is the one to send.
    /// </summary>
    Task<bool> RememberAsync(IdempotencyHold hold, int status, string body);

    /// <summary>
    /// The answer the request that won the key's unique index committed; null when it has not answered (a legacy claim), and
    /// <see cref="IdempotencyAnswer.Foreign"/> when the winner was another user's.
    /// </summary>
    Task<IdempotencyAnswer?> WinnerAsync(IdempotencyHold hold);

    /// <summary>Whether a failure is this table's unique index refusing a second row for the key.</summary>
    bool IsKeyConflict(Exception exception);
}

/// <summary>A stored answer: the status and the body a repeat of the key receives.</summary>
internal sealed record IdempotencyAnswer(int Status, string Body)
{
    /// <summary>The key holds another user's answer: the repeat is refused, and nothing stored is read into it.</summary>
    public static readonly IdempotencyAnswer Foreign = new(0, string.Empty);
}

internal enum IdempotencyOutcome
{
    /// <summary>The request carries no company, so there is no key table to use; the route runs as without a key.</summary>
    Unkeyed,
    Proceed,
    Replay,
    InProgress,
}

/// <summary>
/// The key of one request while the filter holds it: what the store found, and the session lock it holds on the context's
/// connection. Disposing releases the lock and closes the connection.
/// </summary>
internal sealed class IdempotencyHold : IAsyncDisposable
{
    public static readonly IdempotencyHold Unkeyed =
        new(IdempotencyOutcome.Unkeyed, default, userId: null, string.Empty, string.Empty, release: null);

    private Func<IdempotencyHold, ValueTask>? _release;

    public IdempotencyHold(
        IdempotencyOutcome outcome,
        TenantId tenantId,
        Guid? userId,
        string key,
        string endpoint,
        Func<IdempotencyHold, ValueTask>? release)
    {
        Outcome = outcome;
        TenantId = tenantId;
        UserId = userId;
        Key = key;
        Endpoint = endpoint;
        _release = release;
    }

    public IdempotencyOutcome Outcome { get; set; }

    /// <summary>The stored answer a <see cref="IdempotencyOutcome.Replay"/> sends.</summary>
    public IdempotencyAnswer? Answer { get; set; }

    public TenantId TenantId { get; }

    /// <summary>The user of the request, as the key row records it.</summary>
    public Guid? UserId { get; }

    public string Key { get; }

    public string Endpoint { get; }

    /// <summary>Whether the session lock was granted, so the release has one to give back.</summary>
    public bool Locked { get; set; }

    public ValueTask DisposeAsync()
    {
        var release = Interlocked.Exchange(ref _release, null);
        return release?.Invoke(this) ?? ValueTask.CompletedTask;
    }
}

/// <summary>Deletes one module's expired keys; the sweep runs each implementation on a timer.</summary>
public interface IExpiredIdempotencySweeper
{
    Task<IdempotencySweepResult> SweepAsync(CancellationToken cancellationToken);
}

/// <summary>
/// What one sweep did: keys deleted because their answer had outlived them, and keys it refused to delete because they carry no
/// answer. A key row is written only with its answer, so a bodyless row is a claim an earlier version left behind: a
/// command whose outcome nobody recorded, which must never run again. The second number is the operator's queue.
/// </summary>
public sealed record IdempotencySweepResult(int Deleted, int Stuck);

/// <summary>The error code a repeat of a running command answers with.</summary>
public static class IdempotencyErrors
{
    public const string InProgress = "idempotency.in_progress";

    public const string InvalidKey = "idempotency.key_invalid";

    /// <summary>The key holds another user's answer.</summary>
    public const string KeyUsed = "idempotency.key_used";

    public const string Header = "Idempotency-Key";
}
