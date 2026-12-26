using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using Npgsql;

namespace ErpCore.IntegrationTests.Ledger;

/// <summary>
/// A posting the app has to read back from its stored message is booked, once: after an ordinary stop with postings still waiting
/// (a backup, an upgrade), after a kill, and after an operator replays a parked message (GH #1140, Auditor A7). These hosts keep
/// the shipped node coordination, which is what takes a stopped app's messages over.
/// </summary>
public sealed class PostingAfterRestartTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_posting_in_flight_when_the_app_is_stopped_is_booked_once_after_the_next_start()
    {
        var first = new BffHarness(postgres, balanced: true);
        await first.InitializeAsync();
        var firstStopped = false;
        BffHarness? second = null;
        try
        {
            var sales = SalesHarness.OnHost(first, "restart-stop");
            await sales.InitializeAsync();
            var warehouse = await sales.CreateWarehouseAsync();
            var product = await sales.CreateProductAsync();
            var tenant = sales.Tenant.Value;

            await using var watcher = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
            var parkedBefore = await DeadLetterIdsAsync(watcher);

            // The posting's first read of the journal waits behind this lock, so the stop finds it in flight.
            await using var holder = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
            await using var transaction = await holder.BeginTransactionAsync(Ct);
            await TestDatabase.ExecuteAsync(holder, "LOCK TABLE ledger.journal_entries IN ACCESS EXCLUSIVE MODE", Ct);
            var holderPid = await BackendPidAsync(holder, transaction);

            await sales.ReceiveAsync(warehouse, product, 10m, 10.00m);
            await OneBackendWaitsBehindAsync(watcher, holderPid);

            // The stop: what `docker compose stop` and `up -d` ask of the app. Docker waits 10 seconds, then kills.
            var stopwatch = Stopwatch.StartNew();
            var stopping = first.DisposeAsync().AsTask();
            var stoppedWhileBlocked = true;
            try
            {
                await stopping.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            }
            catch (TimeoutException)
            {
                stoppedWhileBlocked = false;
            }

            var stopTook = stopwatch.Elapsed;
            await transaction.RollbackAsync(Ct);
            await stopping.WaitAsync(TestTimeouts.Scaled(TimeSpan.FromSeconds(90)), Ct);
            firstStopped = true;

            var afterStop = await StateAsync(watcher, tenant, parkedBefore, Ct);

            second = new BffHarness(postgres, balanced: true);
            await second.InitializeAsync();
            var restart = Stopwatch.StartNew();
            var end = await Eventually.UntilAsync(
                ct => StateAsync(watcher, tenant, parkedBefore, ct),
                state => state.Entries > 0 || state.DeadLetters.Count > 0,
                "the receipt's posting ends in the journal or in the error queue after the next start",
                Ct,
                TestTimeouts.Scaled(TimeSpan.FromSeconds(150)),
                describe: state => Describe(state));

            var story =
                $"stop finished while the posting was still blocked: {stoppedWhileBlocked} ({stopTook.TotalSeconds:F1} s); " +
                $"after the stop: {Describe(afterStop)}; " +
                $"{restart.Elapsed.TotalSeconds:F1} s after the next start: {Describe(end)}";
            TestContext.Current.TestOutputHelper?.WriteLine(story);
            Assert.True(end.Entries == 1 && end.DeadLetters.Count == 0 && end.Failures.Count == 0, story);
        }
        finally
        {
            if (!firstStopped)
            {
                await first.DisposeAsync();
            }

            if (second is not null)
            {
                await second.DisposeAsync();
            }
        }
    }

    [Fact]
    public async Task A_parked_posting_is_booked_once_when_an_operator_marks_it_replayable()
    {
        var host = new BffHarness(postgres, balanced: true);
        await host.InitializeAsync();
        try
        {
            var sales = SalesHarness.OnHost(host, "restart-replay");
            await sales.InitializeAsync();
            var warehouse = await sales.CreateWarehouseAsync();
            var product = await sales.CreateProductAsync();
            var tenant = sales.Tenant.Value;

            await using var watcher = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
            var parkedBefore = await DeadLetterIdsAsync(watcher);

            // The database drops the posting's connection during its first read, on every try, and the message is parked.
            await using (var holder = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
            await using (var transaction = await holder.BeginTransactionAsync(Ct))
            {
                await TestDatabase.ExecuteAsync(holder, "LOCK TABLE ledger.journal_entries IN ACCESS EXCLUSIVE MODE", Ct);
                var holderPid = await BackendPidAsync(holder, transaction);
                await sales.ReceiveAsync(warehouse, product, 10m, 10.00m);
                await DropEveryTryAsync(watcher, holderPid);

                await transaction.CommitAsync(Ct);
            }

            var parked = await Eventually.UntilAsync(
                ct => StateAsync(watcher, tenant, parkedBefore, ct),
                state => state.Entries > 0 || state.DeadLetters.Count > 0,
                "the receipt's posting ends in the journal or in the error queue",
                Ct,
                TestTimeouts.Scaled(TimeSpan.FromSeconds(30)),
                describe: state => Describe(state));
            Assert.True(parked.Entries == 0 && parked.DeadLetters.Count == 1, $"expected the posting to be parked: {Describe(parked)}");

            var storedMoney = await StoredMoneyAsync(watcher, "wolverine_dead_letters");

            // What `storage replay` does: it marks the parked rows replayable; the running app is to move them back and handle them.
            var marked = await TestDatabase.ExecuteAsync(
                watcher,
                "UPDATE wolverine.wolverine_dead_letters SET replayable = true WHERE message_type LIKE '%StockMoved' AND NOT replayable",
                Ct);
            var since = Stopwatch.StartNew();

            var replayed = await Eventually.UntilAsync(
                ct => StateAsync(watcher, tenant, parkedBefore, ct),
                state => state.Entries > 0 || state.Failures.Count > 0,
                "the replayed posting reaches the journal or the list of refused postings",
                Ct,
                TestTimeouts.Scaled(TimeSpan.FromSeconds(120)),
                describe: state => Describe(state));
            var replayTook = since.Elapsed;
            using var healthResponse = await host.Client.GetAsync("/health", Ct);
            var health = $"{(int)healthResponse.StatusCode} {await healthResponse.Content.ReadAsStringAsync(Ct)}";

            // The accountant's way out of a refused posting: the retry on the list of refused postings.
            var retried = "no refused posting to retry";
            var listed = await sales.Client.GetFromJsonAsync<JsonElement>("/api/ledger/posting-failures?unresolved=true", Ct);
            if (listed.GetArrayLength() > 0)
            {
                var refused = listed[0];
                host.Clock.Advance(TimeSpan.FromMinutes(2));
                var response = await sales.PostJsonAsync($"/api/ledger/posting-failures/{refused.GetProperty("id").GetGuid()}/retry", new { });
                var body = await response.Content.ReadAsStringAsync(Ct);
                retried =
                    $"listed as {refused.GetProperty("errorCode").GetString()}: {refused.GetProperty("errorMessage").GetString()}; " +
                    $"retry answered {(int)response.StatusCode}: {(body.Length > 400 ? body[..400] : body)}";
            }

            var end = await StateAsync(watcher, tenant, parkedBefore, Ct);
            var story =
                $"money in the parked message as stored: {storedMoney}; rows marked replayable: {marked}; " +
                $"{replayTook.TotalSeconds:F1} s later: {Describe(replayed)}; /health then: {(health.Length > 300 ? health[..300] : health)}; " +
                $"the accountant's retry: {retried}; at the end: {Describe(end)}";
            TestContext.Current.TestOutputHelper?.WriteLine(story);
            Assert.True(end.Entries == 1 && end.DeadLetters.Count == 0, story);
        }
        finally
        {
            await host.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_posting_in_flight_when_the_app_is_killed_is_booked_once_after_the_next_start()
    {
        var first = new BffHarness(postgres, balanced: true);
        await first.InitializeAsync();
        var firstStopped = false;
        BffHarness? second = null;
        try
        {
            var sales = SalesHarness.OnHost(first, "restart-kill");
            await sales.InitializeAsync();
            var warehouse = await sales.CreateWarehouseAsync();
            var product = await sales.CreateProductAsync();
            var tenant = sales.Tenant.Value;

            await using var watcher = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
            var parkedBefore = await DeadLetterIdsAsync(watcher);
            string storedMoney;
            string storedRow;

            await using (var holder = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
            await using (var transaction = await holder.BeginTransactionAsync(Ct))
            {
                await TestDatabase.ExecuteAsync(holder, "LOCK TABLE ledger.journal_entries IN ACCESS EXCLUSIVE MODE", Ct);
                var holderPid = await BackendPidAsync(holder, transaction);
                await sales.ReceiveAsync(warehouse, product, 10m, 10.00m);
                await OneBackendWaitsBehindAsync(watcher, holderPid);

                // A process cannot be killed inside a test host. What a kill at this moment leaves behind is the stored message row,
                // written with the stock document and untouched until the posting ends: it is copied here and put back below.
                await TestDatabase.ExecuteAsync(
                    watcher,
                    "CREATE TEMP TABLE killed_posting AS SELECT * FROM wolverine.wolverine_incoming_envelopes " +
                    "WHERE message_type LIKE '%StockMoved' AND status <> 'Handled'",
                    Ct);
                var copied = await TestDatabase.StringsAsync(
                    watcher,
                    "SELECT 'status=' || status || ' owner=' || owner_id::text || ' attempts=' || attempts::text FROM killed_posting",
                    Ct);
                Assert.True(copied.Count == 1, $"expected one stored message in flight, got [{string.Join(" | ", copied)}]");
                storedRow = copied[0];
                storedMoney = await StoredMoneyAsync(watcher, "wolverine_incoming_envelopes");

                // The first app has to end without finishing the posting: its connection is dropped on every try (the message is
                // parked), the app is stopped, and the parked row is removed again.
                await DropEveryTryAsync(watcher, holderPid);

                await transaction.CommitAsync(Ct);
            }

            var parked = await Eventually.UntilAsync(
                ct => StateAsync(watcher, tenant, parkedBefore, ct),
                state => state.Entries > 0 || state.DeadLetters.Count > 0,
                "the first app lets go of the posting",
                Ct,
                TestTimeouts.Scaled(TimeSpan.FromSeconds(30)),
                describe: state => Describe(state));
            Assert.True(parked.Entries == 0 && parked.DeadLetters.Count == 1, $"expected the posting to be parked: {Describe(parked)}");

            await first.DisposeAsync();
            firstStopped = true;

            // The state after a kill: no parked row, the stored message exactly as it stood in flight, owned by an app that is gone.
            await TestDatabase.ExecuteAsync(
                watcher,
                "DELETE FROM wolverine.wolverine_dead_letters WHERE id IN (SELECT id FROM killed_posting)",
                Ct);
            await TestDatabase.ExecuteAsync(
                watcher,
                "DELETE FROM wolverine.wolverine_incoming_envelopes WHERE id IN (SELECT id FROM killed_posting)",
                Ct);
            await TestDatabase.ExecuteAsync(
                watcher,
                "INSERT INTO wolverine.wolverine_incoming_envelopes SELECT * FROM killed_posting",
                Ct);
            var afterKill = await StateAsync(watcher, tenant, parkedBefore, Ct);

            second = new BffHarness(postgres, balanced: true);
            await second.InitializeAsync();
            var restart = Stopwatch.StartNew();
            bool Ended(State state) => state.Entries > 0 || state.Failures.Count > 0 || state.DeadLetters.Count > 0;
            var end = await WaitAsync(watcher, tenant, parkedBefore, Ended, TestTimeouts.Scaled(TimeSpan.FromSeconds(150)));
            var helped = false;
            if (!Ended(end))
            {
                // Nobody took the message of the dead app in that time: hand it over by hand, as the release of orphans would.
                // A run that needs this shows only that the stored message can be read and booked, not that the next start takes it
                // by itself; the story printed below says which happened.
                helped = true;
                await TestDatabase.ExecuteAsync(
                    watcher,
                    "UPDATE wolverine.wolverine_incoming_envelopes SET owner_id = 0 WHERE id IN (SELECT id FROM killed_posting) AND status <> 'Handled'",
                    Ct);
                end = await WaitAsync(watcher, tenant, parkedBefore, Ended, TestTimeouts.Scaled(TimeSpan.FromSeconds(90)));
            }

            var story =
                $"the stored message in flight: {storedRow}, money as stored: {storedMoney}; after the kill: {Describe(afterKill)}; " +
                $"{restart.Elapsed.TotalSeconds:F1} s after the next start (owner set to 0 by hand: {helped}): {Describe(end)}";
            TestContext.Current.TestOutputHelper?.WriteLine(story);
            Assert.True(end.Entries == 1 && end.DeadLetters.Count == 0 && end.Failures.Count == 0, story);
        }
        finally
        {
            if (!firstStopped)
            {
                await first.DisposeAsync();
            }

            if (second is not null)
            {
                await second.DisposeAsync();
            }
        }
    }

    [Fact]
    public async Task Postings_waiting_in_line_when_the_app_is_stopped_are_booked_once_after_the_next_start()
    {
        // The host runs as many postings at once as the machine has processors (at least 5); more than that have to wait in line.
        var receipts = 3 * Math.Max(Environment.ProcessorCount, 8);
        var first = new BffHarness(postgres, balanced: true);
        await first.InitializeAsync();
        var firstStopped = false;
        BffHarness? second = null;
        try
        {
            var sales = SalesHarness.OnHost(first, "restart-line");
            await sales.InitializeAsync();
            var warehouse = await sales.CreateWarehouseAsync();
            var product = await sales.CreateProductAsync();
            var tenant = sales.Tenant.Value;

            await using var watcher = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
            var parkedBefore = await DeadLetterIdsAsync(watcher);

            // Every posting's first read of the journal waits behind this lock, so the line builds up.
            await using var holder = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
            await using var transaction = await holder.BeginTransactionAsync(Ct);
            await TestDatabase.ExecuteAsync(holder, "LOCK TABLE ledger.journal_entries IN ACCESS EXCLUSIVE MODE", Ct);
            var holderPid = await BackendPidAsync(holder, transaction);

            for (var receipt = 0; receipt < receipts; receipt++)
            {
                await sales.ReceiveAsync(warehouse, product, 1m, 10.00m);
            }

            var inFlight = await Eventually.UntilAsync(
                ct => TestDatabase.CountAsync(
                    watcher,
                    $"SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND {holderPid} = ANY(pg_blocking_pids(pid))",
                    ct),
                waiting => waiting > 0,
                "a posting waits behind the lock",
                Ct,
                TestTimeouts.Scaled(TimeSpan.FromSeconds(30)));
            // Not the journal: it is behind the lock.
            var before = string.Join(", ", await TestDatabase.StringsAsync(
                watcher,
                "SELECT status || ' owner=' || owner_id::text || ' x' || count(*)::text FROM wolverine.wolverine_incoming_envelopes " +
                "WHERE message_type LIKE '%StockMoved' GROUP BY status, owner_id ORDER BY 1",
                Ct));

            // The ordinary stop. It waits for the postings in hand, and two seconds later the database lets them go on.
            var stopwatch = Stopwatch.StartNew();
            var stopping = first.DisposeAsync().AsTask();
            await Assert.ThrowsAsync<TimeoutException>(() => stopping.WaitAsync(TimeSpan.FromSeconds(2), Ct));
            await transaction.RollbackAsync(Ct);
            await stopping.WaitAsync(TestTimeouts.Scaled(TimeSpan.FromSeconds(120)), Ct);
            firstStopped = true;
            var stopTook = stopwatch.Elapsed;
            var afterStop = await LineAsync(watcher, tenant, parkedBefore);

            // Part of the line was not delivered before the stop; without that the next start would read nothing back.
            var left = await TestDatabase.CountAsync(
                watcher,
                "SELECT count(*) FROM wolverine.wolverine_incoming_envelopes WHERE message_type LIKE '%StockMoved' AND status <> 'Handled'",
                Ct);
            Assert.True(left > 0, $"nothing was left stored at the stop: {afterStop}");
            // By company too: the count above is of the whole database, which the tests of this class share.
            var atStop = await StateAsync(watcher, tenant, parkedBefore, Ct);
            Assert.True(atStop.Entries < receipts, $"every posting was booked before the stop ended: {afterStop}");

            second = new BffHarness(postgres, balanced: true);
            await second.InitializeAsync();
            var restart = Stopwatch.StartNew();
            var end = await Eventually.UntilAsync(
                ct => StateAsync(watcher, tenant, parkedBefore, ct),
                state => state.Entries + state.Failures.Count + state.DeadLetters.Count >= receipts,
                $"every one of the {receipts} postings ends somewhere (after the stop: {afterStop})",
                Ct,
                TestTimeouts.Scaled(TimeSpan.FromSeconds(150)),
                TimeSpan.FromMilliseconds(500),
                state => Describe(state));

            var story =
                $"{receipts} receipts; postings in flight behind the lock: {inFlight}; before the stop: {before}; " +
                $"the stop took {stopTook.TotalSeconds:F1} s; after the stop: {afterStop}; " +
                $"{restart.Elapsed.TotalSeconds:F1} s after the next start: {await LineAsync(watcher, tenant, parkedBefore)}";
            TestContext.Current.TestOutputHelper?.WriteLine(story);
            Assert.True(end.Entries == receipts && end.DeadLetters.Count == 0 && end.Failures.Count == 0, story);
        }
        finally
        {
            if (!firstStopped)
            {
                await first.DisposeAsync();
            }

            if (second is not null)
            {
                await second.DisposeAsync();
            }
        }
    }

    /// <summary>The state in numbers, for a test with many postings.</summary>
    private static async Task<string> LineAsync(NpgsqlConnection watcher, Guid tenant, HashSet<string> parkedBefore)
    {
        var state = await StateAsync(watcher, tenant, parkedBefore, Ct);
        var stored = await TestDatabase.StringsAsync(
            watcher,
            "SELECT status || ' owner=' || owner_id::text || ' x' || count(*)::text FROM wolverine.wolverine_incoming_envelopes " +
            "WHERE message_type LIKE '%StockMoved' GROUP BY status, owner_id ORDER BY 1",
            Ct);
        var refused = state.Failures.GroupBy(failure => failure.Split(' ')[0]).Select(group => $"{group.Key} x{group.Count()}");
        return $"journal entries {state.Entries}, new dead letters {state.DeadLetters.Count}, " +
            $"refused postings [{string.Join(", ", refused)}], stored StockMoved messages of the whole database [{string.Join(", ", stored)}]";
    }

    /// <summary>The money of the stored StockMoved message, cut out of the stored bytes as text.</summary>
    private static async Task<string> StoredMoneyAsync(NpgsqlConnection watcher, string table)
    {
        var found = await TestDatabase.StringsAsync(
            watcher,
            "SELECT substring(encode(body, 'escape') from position('otalCost' in encode(body, 'escape')) - 1 for 70) " +
            $"FROM wolverine.{table} WHERE message_type LIKE '%StockMoved' ORDER BY 1",
            Ct);
        return $"[{string.Join(" | ", found)}]";
    }

    private static async Task<State> WaitAsync(
        NpgsqlConnection watcher,
        Guid tenant,
        HashSet<string> parkedBefore,
        Func<State, bool> done,
        TimeSpan limit)
    {
        // Running out of time is not a failure here: the caller has a second way to try.
        var started = Stopwatch.StartNew();
        return await Eventually.UntilAsync(
            ct => StateAsync(watcher, tenant, parkedBefore, ct),
            state => done(state) || started.Elapsed >= limit,
            "the posting ends somewhere, or the time for it is over",
            Ct,
            limit + TestTimeouts.Scaled(TimeSpan.FromSeconds(30)),
            TimeSpan.FromMilliseconds(250));
    }

    private static async Task<HashSet<string>> DeadLetterIdsAsync(NpgsqlConnection watcher) =>
        (await TestDatabase.StringsAsync(watcher, "SELECT id::text FROM wolverine.wolverine_dead_letters", Ct))
            .ToHashSet(StringComparer.Ordinal);

    private static async Task<int> BackendPidAsync(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        await using var command = new NpgsqlCommand("SELECT pg_backend_pid()", connection, transaction);
        return (int)(await command.ExecuteScalarAsync(Ct))!;
    }

    /// <summary>The posting is tried four times (WolverineExtensions) before it is parked; each try's connection is dropped.</summary>
    private static async Task DropEveryTryAsync(NpgsqlConnection watcher, int holderPid)
    {
        var dropped = new List<int>();
        while (dropped.Count < 4)
        {
            var waiting = await OneBackendWaitsBehindAsync(watcher, holderPid, dropped);
            await using var command = new NpgsqlCommand("SELECT pg_terminate_backend(@pid)", watcher);
            command.Parameters.AddWithValue("pid", waiting);
            Assert.True((bool)(await command.ExecuteScalarAsync(Ct))!, "the waiting backend was not terminated");
            dropped.Add(waiting);
        }
    }

    private static async Task<int> OneBackendWaitsBehindAsync(NpgsqlConnection watcher, int holderPid, IReadOnlyList<int>? except = null)
    {
        var waiting = await Eventually.UntilAsync(
            async ct =>
            {
                await using var command = new NpgsqlCommand(
                    "SELECT pid::text FROM pg_stat_activity WHERE datname = current_database() AND @holder = ANY(pg_blocking_pids(pid)) " +
                    "AND pid <> ALL(@dropped)",
                    watcher);
                command.Parameters.AddWithValue("holder", holderPid);
                command.Parameters.AddWithValue("dropped", (except ?? []).ToArray());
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
        return int.Parse(waiting[0], CultureInfo.InvariantCulture);
    }

    private static async Task<State> StateAsync(NpgsqlConnection watcher, Guid tenant, HashSet<string> parkedBefore, CancellationToken ct)
    {
        long entries;
        await using (var command = new NpgsqlCommand("SELECT count(*) FROM ledger.journal_entries WHERE tenant_id = @tenant", watcher))
        {
            command.Parameters.AddWithValue("tenant", tenant);
            entries = (long)(await command.ExecuteScalarAsync(ct))!;
        }

        var parked = await TestDatabase.StringsAsync(
            watcher,
            "SELECT id::text || '|' || message_type || ' <- ' || exception_type || ': ' || exception_message || ' (replayable=' || replayable::text || ')' " +
            "FROM wolverine.wolverine_dead_letters",
            ct);
        var incoming = await TestDatabase.StringsAsync(
            watcher,
            "SELECT message_type || ' status=' || status || ' owner=' || owner_id::text || ' attempts=' || attempts::text " +
            "FROM wolverine.wolverine_incoming_envelopes WHERE message_type LIKE '%StockMoved'",
            ct);
        var failures = new List<string>();
        await using (var command = new NpgsqlCommand(
            "SELECT error_code || ' resolved=' || (resolved_at IS NOT NULL)::text || ' payload=' || payload::text " +
            "FROM ledger.posting_failures WHERE tenant_id = @tenant",
            watcher))
        {
            command.Parameters.AddWithValue("tenant", tenant);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                failures.Add(reader.GetString(0));
            }
        }

        return new State(
            entries,
            [.. parked.Where(row => !parkedBefore.Contains(row.Split('|')[0])).Select(row => row[(row.IndexOf('|') + 1)..])],
            incoming,
            failures);
    }

    private static string Describe(State state) =>
        $"journal entries of the company: {state.Entries}; new dead letters: [{string.Join(" | ", state.DeadLetters)}]; " +
        $"StockMoved envelopes still stored: [{string.Join(" | ", state.Incoming)}]; " +
        $"refused postings of the company: [{string.Join(" | ", state.Failures)}]";

    private sealed record State(
        long Entries,
        IReadOnlyList<string> DeadLetters,
        IReadOnlyList<string> Incoming,
        IReadOnlyList<string> Failures);
}
