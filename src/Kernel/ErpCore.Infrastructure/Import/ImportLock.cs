using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace ErpCore.Infrastructure.Import;

/// <summary>
/// One import at a time per company and entity, over every server process: a session advisory lock on a connection of its own, so
/// it spans the many transactions of one import. The connection is not pooled: closing it ends the session, and with it the lock, on every
/// path out, a cancelled or failed one included. The lock only keeps two imports apart; what keeps a record from being saved twice is the
/// table's unique index.
/// </summary>
public sealed class ImportLock(IConfiguration configuration)
{
    /// <summary>The lock class is a keyspace of its own beside the idempotency locks, which use the same two-int form.</summary>
    private const string LockClass = "erpcore.import";

    private readonly string? _connectionString = Unpooled(configuration.GetConnectionString(ConnectionStringNames.Runtime));

    /// <summary>Takes the lock without waiting; null when another import holds it. Disposing the answer gives it back.</summary>
    public async Task<IAsyncDisposable?> TryAcquireAsync(TenantId tenantId, string entity, CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(_connectionString
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringNames.Runtime}' is missing."));
        var held = new Hold(connection, $"{tenantId.Value}|{entity}");
        try
        {
            await connection.OpenAsync(cancellationToken);
            if (await held.RunAsync("SELECT pg_try_advisory_lock(hashtext(@class), hashtext(@resource))", cancellationToken))
            {
                return held;
            }
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }

        await connection.DisposeAsync();
        return null;
    }

    private static string? Unpooled(string? connectionString) =>
        connectionString is null ? null : new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString;

    private sealed class Hold(NpgsqlConnection connection, string resource) : IAsyncDisposable
    {
        public async Task<bool> RunAsync(string sql, CancellationToken cancellationToken)
        {
            await using var command = new NpgsqlCommand(sql, connection);
            command.Parameters.AddWithValue("class", LockClass);
            command.Parameters.AddWithValue("resource", resource);
            return (bool) (await command.ExecuteScalarAsync(cancellationToken))!;
        }

        /// <summary>
        /// Unlocks before closing, so the next import does not have to wait for the server to notice the closed connection. When the
        /// unlock fails the connection is gone or about to be, and the lock goes with it: the import's own answer stands.
        /// </summary>
        public async ValueTask DisposeAsync()
        {
            try
            {
                await RunAsync("SELECT pg_advisory_unlock(hashtext(@class), hashtext(@resource))", CancellationToken.None);
            }
            catch (Exception exception) when (exception is NpgsqlException or InvalidOperationException)
            {
            }
            finally
            {
                await connection.DisposeAsync();
            }
        }
    }
}
