using System.Data.Common;
using ErpCore.SharedKernel;

namespace ErpCore.Infrastructure.Idempotency;

/// <summary>
/// The in-progress marker of a keyed command: a session lock on the connection the command runs on. It only decides whether a repeat
/// answers <c>idempotency.in_progress</c> or waits for nothing; it never guards against a second execution. That guard is the unique
/// index on the key table, which the command's own transaction writes into.
/// </summary>
internal interface IIdempotencyLock
{
    /// <summary>Takes the lock without waiting; false when another session holds it.</summary>
    Task<bool> TryAcquireAsync(DbConnection connection, string module, string resource, CancellationToken cancellationToken);

    /// <summary>Gives the lock back; false when this session did not hold it.</summary>
    Task<bool> ReleaseAsync(DbConnection connection, string module, string resource);
}

/// <summary>
/// <c>pg_try_advisory_lock(int4, int4)</c>: the class is the hash of the module, the object the hash of the company, endpoint and key.
/// The two-int form is a keyspace of its own (<c>objsubid = 2</c> in <c>pg_locks</c>); every other advisory lock in ErpCore takes
/// the single bigint form. Two running keys of one module whose hashes collide (about 2⁻³² per pair) only make one of them answer
/// in progress until the other finishes: a transient 409, never a second execution, because the unique index is the guard.
/// The lock is a session lock, so it outlives the command's transaction and ends with the request: the filter releases it explicitly,
/// and PostgreSQL drops it with the backend when the process or the connection dies.
/// </summary>
internal sealed class IdempotencyLock : IIdempotencyLock
{
    private const string TryAcquire = "SELECT pg_try_advisory_lock(hashtext(@class), hashtext(@resource))";

    private const string Release = "SELECT pg_advisory_unlock(hashtext(@class), hashtext(@resource))";

    /// <summary>The text whose hash is the lock class of one module's keys.</summary>
    public static string ClassText(string module) => "erpcore.idempotency:" + module;

    /// <summary>The text whose hash is the lock object of one key: company, endpoint and key.</summary>
    public static string Resource(TenantId tenantId, string endpoint, string key) => $"{tenantId.Value}|{endpoint}|{key}";

    public Task<bool> TryAcquireAsync(DbConnection connection, string module, string resource, CancellationToken cancellationToken) =>
        RunAsync(connection, TryAcquire, module, resource, cancellationToken);

    public Task<bool> ReleaseAsync(DbConnection connection, string module, string resource) =>
        RunAsync(connection, Release, module, resource, CancellationToken.None);

    private static async Task<bool> RunAsync(
        DbConnection connection,
        string sql,
        string module,
        string resource,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var lockClass = command.CreateParameter();
        lockClass.ParameterName = "class";
        lockClass.Value = ClassText(module);
        command.Parameters.Add(lockClass);
        var lockResource = command.CreateParameter();
        lockResource.ParameterName = "resource";
        lockResource.Value = resource;
        command.Parameters.Add(lockResource);
        return (bool) (await command.ExecuteScalarAsync(cancellationToken))!;
    }
}
