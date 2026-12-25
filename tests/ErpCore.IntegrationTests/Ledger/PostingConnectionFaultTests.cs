using System.Diagnostics;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using Npgsql;

namespace ErpCore.IntegrationTests.Ledger;

/// <summary>
/// A database fault in the middle of a posting is retried, not parked (decision 99). The database drops the ledger's connection
/// during one posting, exactly once, and is healthy again at once, as a restart or a failover does: a goods receipt is posted, the
/// ledger's posting is made to wait, its backend is terminated, and the wait is released. One retry books the receipt.
///
/// The three cases are the three depths the fault arrives at. A raw SQL command (the chart's advisory lock) throws Npgsql's own
/// exception. A query through EF Core wraps it once, in an InvalidOperationException; SaveChanges wraps it twice, around a
/// DbUpdateException. A retry rule that looks at the outer exception, or one level down, parks the message.
/// </summary>
public sealed class PostingConnectionFaultTests(PostgresFixture postgres, SharedHost host)
    : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "posting-fault");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task Control_a_connection_dropped_while_the_posting_waits_for_the_chart_lock_is_retried_and_the_receipt_is_booked()
    {
        var tenant = _sales.Tenant.Value.ToString();
        var outcome = await DropTheLedgersConnectionAsync((holder, transaction) =>
        {
            // The key LedgerDbContext.LockChartAsync takes with Database.ExecuteSqlAsync, which no execution strategy wraps.
            var command = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext(@tenant))", holder, transaction);
            command.Parameters.AddWithValue("tenant", tenant);
            return command;
        });

        Assert.True(outcome.Entries == 1 && outcome.DeadLetters.Count == 0, Describe(outcome));
    }

    [Theory]
    [InlineData("SHARE ROW EXCLUSIVE")] // reads pass, the INSERT of the entry waits: the fault arrives in SaveChangesAsync
    [InlineData("ACCESS EXCLUSIVE")] // the first read of the journal waits: the fault arrives in a query
    public async Task A_connection_dropped_while_the_posting_reads_or_writes_the_journal_is_retried_and_the_receipt_is_booked(
        string lockMode)
    {
        var outcome = await DropTheLedgersConnectionAsync((holder, transaction) =>
            new NpgsqlCommand($"LOCK TABLE ledger.journal_entries IN {lockMode} MODE", holder, transaction));

        Assert.True(outcome.Entries == 1 && outcome.DeadLetters.Count == 0, Describe(outcome));
    }

    /// <summary>
    /// Posts a receipt while <paramref name="block"/> makes the ledger's posting wait, terminates the waiting backend, releases the
    /// wait, and returns where the posting ended: in the journal or in the error queue.
    /// </summary>
    private async Task<Outcome> DropTheLedgersConnectionAsync(Func<NpgsqlConnection, NpgsqlTransaction, NpgsqlCommand> block)
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync();

        await using var watcher = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var parkedBefore = (await TestDatabase.StringsAsync(watcher, "SELECT id::text FROM wolverine.wolverine_dead_letters", Ct))
            .ToHashSet(StringComparer.Ordinal);

        await using var holder = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var transaction = await holder.BeginTransactionAsync(Ct);
        await using (var command = block(holder, transaction))
        {
            await command.ExecuteNonQueryAsync(Ct);
        }

        int holderPid;
        await using (var command = new NpgsqlCommand("SELECT pg_backend_pid()", holder, transaction))
        {
            holderPid = (int)(await command.ExecuteScalarAsync(Ct))!;
        }

        // The receipt is Inventory's and commits; the ledger posts it from the StockMoved event the same transaction left in the outbox.
        await _sales.ReceiveAsync(warehouse, product, 10m, 10.00m);

        var waiting = await Eventually.UntilAsync(
            async ct =>
            {
                await using var command = new NpgsqlCommand(
                    "SELECT pid::text FROM pg_stat_activity WHERE datname = current_database() AND @holder = ANY(pg_blocking_pids(pid))",
                    watcher);
                command.Parameters.AddWithValue("holder", holderPid);
                var pids = new List<string>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    pids.Add(reader.GetString(0));
                }

                return pids;
            },
            pids => pids.Count == 1,
            "the ledger's posting waits behind the test's lock",
            Ct,
            TestTimeouts.Scaled(TimeSpan.FromSeconds(30)),
            describe: pids => $"waiting backends=[{string.Join(", ", pids)}]");

        // The fault: the database closes that one connection (57P01, what a restart does to all of them), then is healthy again.
        await using (var command = new NpgsqlCommand("SELECT pg_terminate_backend(@pid)", watcher))
        {
            command.Parameters.AddWithValue("pid", int.Parse(waiting[0], System.Globalization.CultureInfo.InvariantCulture));
            Assert.True((bool)(await command.ExecuteScalarAsync(Ct))!, "the waiting backend was not terminated");
        }

        await transaction.CommitAsync(Ct);
        var since = Stopwatch.StartNew();

        var tenant = _sales.Tenant.Value;
        return await Eventually.UntilAsync(
            async ct =>
            {
                long entries;
                await using (var command = new NpgsqlCommand("SELECT count(*) FROM ledger.journal_entries WHERE tenant_id = @tenant", watcher))
                {
                    command.Parameters.AddWithValue("tenant", tenant);
                    entries = (long)(await command.ExecuteScalarAsync(ct))!;
                }

                var parked = await TestDatabase.StringsAsync(
                    watcher,
                    "SELECT id::text || '|' || message_type || ' <- ' || exception_type || ': ' || exception_message " +
                    "FROM wolverine.wolverine_dead_letters",
                    ct);
                return new Outcome(
                    entries,
                    [.. parked.Where(row => !parkedBefore.Contains(row.Split('|')[0])).Select(row => row[(row.IndexOf('|') + 1)..])],
                    since.Elapsed);
            },
            outcome => outcome.Entries > 0 || outcome.DeadLetters.Count > 0,
            "the receipt's posting ends in the journal or in the error queue",
            Ct,
            TestTimeouts.Scaled(TimeSpan.FromSeconds(30)),
            describe: Describe);
    }

    private static string Describe(Outcome outcome) =>
        $"journal entries of the company: {outcome.Entries}; new dead letters: [{string.Join(" | ", outcome.DeadLetters)}]; " +
        $"{outcome.After.TotalMilliseconds:F0} ms after the database was healthy again";

    private sealed record Outcome(long Entries, IReadOnlyList<string> DeadLetters, TimeSpan After);
}
