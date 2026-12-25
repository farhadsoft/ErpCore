using Npgsql;

namespace ErpCore.IntegrationTests;

/// <summary>
/// Makes two writes race on purpose. An owner connection holds <c>SHARE ROW EXCLUSIVE</c> on a table: reads pass, so each
/// request makes its "is it there yet?" check, but every insert or update waits. Once the given number of backends wait on the holder
/// the lock is released, and they all write at once, each one on the strength of a check the other made stale.
/// </summary>
internal static class TableLockRace
{
    public static Task<HttpResponseMessage[]> RunAsync(
        string migrationsConnectionString,
        string table,
        CancellationToken cancellationToken,
        params Func<Task<HttpResponseMessage>>[] writes) =>
        RunBehindAsync(migrationsConnectionString, $"LOCK TABLE {table} IN SHARE ROW EXCLUSIVE MODE", cancellationToken, writes);

    /// <summary>The same race behind any lock a statement takes for its transaction, such as an advisory lock the writes ask for.</summary>
    public static async Task<HttpResponseMessage[]> RunBehindAsync(
        string migrationsConnectionString,
        string lockStatement,
        CancellationToken cancellationToken,
        params Func<Task<HttpResponseMessage>>[] writes)
    {
        await using var holder = await TestDatabase.OpenOwnerConnectionAsync(migrationsConnectionString, cancellationToken);
        await using var transaction = await holder.BeginTransactionAsync(cancellationToken);
        await using (var command = new NpgsqlCommand(lockStatement, holder, transaction))
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        int holderPid;
        await using (var command = new NpgsqlCommand("SELECT pg_backend_pid()", holder, transaction))
        {
            holderPid = (int)(await command.ExecuteScalarAsync(cancellationToken))!;
        }

        var running = writes.Select(write => Task.Run(write, cancellationToken)).ToArray();

        await using var watcher = await TestDatabase.OpenOwnerConnectionAsync(migrationsConnectionString, cancellationToken);
        await Eventually.UntilAsync(
            async ct =>
            {
                if (running.FirstOrDefault(task => task.IsCompleted) is { } early)
                {
                    var response = await early;
                    throw new InvalidOperationException(
                        $"A write finished ({(int)response.StatusCode}) without waiting for: {lockStatement}");
                }

                await using var command = new NpgsqlCommand(
                    "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND @holder = ANY(pg_blocking_pids(pid))",
                    watcher);
                command.Parameters.AddWithValue("holder", holderPid);
                return (long)(await command.ExecuteScalarAsync(ct))!;
            },
            waiting => waiting >= writes.Length,
            $"{writes.Length} writes waiting on: {lockStatement}",
            cancellationToken,
            TestTimeouts.Scaled(TimeSpan.FromSeconds(15)),
            describe: waiting => $"waiting backends={waiting}");

        await transaction.CommitAsync(cancellationToken);
        return await Task.WhenAll(running);
    }
}
