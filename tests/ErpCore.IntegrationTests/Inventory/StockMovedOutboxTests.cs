using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Wolverine;
using Wolverine.Transports.Tcp;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// <c>StockMoved</c> leaves a posting that owns its transaction through the Wolverine outbox: the envelope is written by the posting's
/// own transaction, so it commits with the movements or not at all. The host routes <c>StockMoved</c> to a durable TCP endpoint that
/// accepts the connection but never acknowledges, so every envelope stays in <c>wolverine.wolverine_outgoing_envelopes</c> where the
/// test can read it. Which transaction writes the envelope is observed directly: with the envelope table locked, the backend that
/// waits to insert must be the one still holding the posting's lock on the stock movements. An envelope published on the bus is
/// stored by a transaction of its own and never satisfies that.
/// </summary>
public sealed class StockMovedOutboxTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private readonly TcpListener _silentEndpoint = new(IPAddress.Loopback, 0);

    private BffHarness _harness = null!;

    private TenantId _tenant;

    private int _port;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        // Listening but never accepting: the kernel completes the connection, Wolverine writes the batch and waits for an answer that
        // never comes, so the outgoing envelopes are neither sent nor marked failed while the test reads them.
        _silentEndpoint.Start();
        var port = _port = ((IPEndPoint)_silentEndpoint.LocalEndpoint).Port;

        _harness = new BffHarness(
            postgres,
            configureServices: services => services.ConfigureWolverine(options =>
                options.PublishMessage<StockMoved>().ToPort(port).UseDurableOutbox()));
        await _harness.InitializeAsync();
        var admin = $"outbox-{Guid.NewGuid():N}@example.com";
        _tenant = await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync()
    {
        await _harness.DisposeAsync();

        // The envelopes parked for the silent endpoint outlive this host in the shared store. Left there, the next test class's host
        // recovers them and sends them to a port nobody serves, and its tracked session waits for them until it times out.
        // The host is stopped, so nothing re-parks one after the delete.
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, CancellationToken.None);
        await TestDatabase.ExecuteAsync(owner, $"DELETE FROM wolverine.wolverine_outgoing_envelopes WHERE destination LIKE 'tcp://%:{_port}%'", CancellationToken.None);

        _silentEndpoint.Stop();
        _silentEndpoint.Dispose();
    }

    [Fact]
    public async Task Each_movement_has_one_StockMoved_envelope_written_by_the_posting_transaction()
    {
        var source = await CreateWarehouseAsync("MAIN");
        var target = await CreateWarehouseAsync("SECOND");
        var product = await CreateProductAsync("P-1");

        var received = await _harness.PostJsonAsync(
            "/api/inventory/receipts",
            new { warehouseId = source, lines = new[] { new { productId = product, quantity = "10", unitCost = "10.00" } } });
        Assert.Equal(HttpStatusCode.Created, received.StatusCode);

        // The outgoing envelope table is locked, so whoever stores the transfer's envelopes has to wait for it. The one waiting must
        // be the posting transaction itself, still open and holding the movements it wrote: an envelope stored by any other
        // transaction (the bus publishing on its own) would wait on a backend that holds no lock on the movements.
        await using var gate = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var locked = await gate.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(gate, "LOCK TABLE wolverine.wolverine_outgoing_envelopes IN EXCLUSIVE MODE", Ct);

        var transfer = _harness.PostJsonAsync(
            "/api/inventory/transfers",
            new { warehouseId = source, targetWarehouseId = target, lines = new[] { new { productId = product, quantity = "4" } } });
        await PostingWaitsOnTheEnvelopesAsync(transfer);
        await locked.RollbackAsync(Ct);

        Assert.Equal(HttpStatusCode.Created, (await AwaitBounded(transfer, "The transfer never finished after the envelope lock was released.")).StatusCode);

        // Three movements (the receipt, and the transfer's two legs), and exactly one envelope for each of them.
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(
            3,
            await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM inventory.stock_movements WHERE product_id = '{product}'", Ct));
        Assert.Equal(3, await EnvelopesForAsync(owner, product));
    }

    [Fact]
    public async Task A_posting_refused_at_its_save_leaves_no_StockMoved_envelope()
    {
        var warehouse = await CreateWarehouseAsync("MAIN");
        var product = await CreateProductAsync("P-1");

        // Positive control: one allowed receipt rides the owned-transaction success path and writes exactly one envelope, so the
        // final count below cannot pass vacuously (0 == 0) if that path ever stops publishing. No sourceKey, so it cannot collide
        // with the race key below.
        var control = await _harness.PostJsonAsync(
            "/api/inventory/receipts",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "10", unitCost = "10.00" } } });
        Assert.Equal(HttpStatusCode.Created, control.StatusCode);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(1, await EnvelopesForAsync(owner, product));

        // The winner is a raw movement under the same key, left uncommitted: it takes neither the source-key lock nor the balance
        // row, and it publishes no envelope, so the control's envelope stays the only one.
        await using var winner = await UncommittedMovement.InsertAsync(
            postgres.MigrationsConnectionString, _tenant.Value, warehouse, product, "race", Ct);

        // The loser owns its transaction: its "already posted?" check passes because the key is not committed, and its movement
        // insert waits on the source-key index for the winner; once the winner commits it fails at SaveChanges. That is the last
        // point a posting can be refused; the envelopes it would have published must not survive it.
        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        var racingContext = scope.ServiceProvider.GetRequiredService<TenantContext>();
        racingContext.Current = _tenant;
        racingContext.UserId = Guid.CreateVersion7();
        var racing = scope.ServiceProvider.GetRequiredService<IStockService>().PostAsync(Receipt(warehouse, product, "race"), null, Ct);
        await WaitUntilBlockedByAsync(racing, winner.Connection);
        await winner.Transaction.CommitAsync(Ct);

        var lost = await AwaitBounded(racing, "The racing posting never finished after the winner committed.");

        // The count staying at the control's 1 proves the refused loser added no envelope while the success path is proven live;
        // and what the loser answered is the refusal.
        Assert.Equal(1, await EnvelopesForAsync(owner, product));
        Assert.Equal(
            2,
            await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM inventory.stock_movements WHERE product_id = '{product}'", Ct));
        Assert.Equal("inventory.already_posted", lost.Error?.Code);
    }

    /// <summary>
    /// Returns once a backend blocked on the outgoing envelope table also holds the row-exclusive lock on the stock movements (that
    /// is, it is the posting transaction, not yet committed).
    /// </summary>
    private async Task PostingWaitsOnTheEnvelopesAsync(Task posting)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await Eventually.UntilAsync(
            async ct =>
            {
                if (posting.IsCompleted)
                {
                    await posting;
                    throw new TimeoutException("No transaction holding the stock movements ever wrote the outgoing envelopes.");
                }

                return await TestDatabase.CountAsync(
                    owner,
                    """
                    SELECT count(*) FROM pg_locks waiting
                    WHERE NOT waiting.granted
                      AND waiting.database = (SELECT oid FROM pg_database WHERE datname = current_database())
                      AND waiting.relation = 'wolverine.wolverine_outgoing_envelopes'::regclass
                      AND EXISTS (
                        SELECT 1 FROM pg_locks held
                        WHERE held.pid = waiting.pid AND held.granted AND held.mode = 'RowExclusiveLock'
                          AND held.database = (SELECT oid FROM pg_database WHERE datname = current_database())
                          AND held.relation = 'inventory.stock_movements'::regclass)
                    """,
                    ct) > 0;
            },
            waiting => waiting,
            "a backend holding the movement locks while it waits on the outgoing envelope table",
            Ct,
            TestTimeouts.Scaled(TimeSpan.FromSeconds(10)),
            describe: waiting => $"moving backend waiting={waiting}");
    }

    /// <summary>The outgoing <c>StockMoved</c> envelopes whose message names the product.</summary>
    private static Task<long> EnvelopesForAsync(NpgsqlConnection owner, Guid product) =>
        TestDatabase.CountAsync(
            owner,
            $"SELECT count(*) FROM wolverine.wolverine_outgoing_envelopes WHERE message_type LIKE '%StockMoved%' AND position(convert_to('{product}', 'UTF8') in body) > 0",
            Ct);

    private static StockPosting Receipt(Guid warehouse, Guid product, string sourceKey) =>
        new(StockMovementKinds.Receipt, warehouse, null, [new StockPostingLine(product, 10m, 10.00m)], sourceKey);

    private async Task<Guid> CreateWarehouseAsync(string code)
    {
        var response = await _harness.PostJsonAsync(
            "/api/inventory/warehouses",
            new { code, name = $"Warehouse {code}", isActive = true });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<Guid> CreateProductAsync(string code)
    {
        var response = await _harness.PostJsonAsync(
            "/api/metadata/records/product",
            new
            {
                data = new Dictionary<string, object?>
                {
                    ["code"] = code,
                    ["name"] = "Widget",
                    ["kind"] = "goods",
                    ["unit"] = "C62",
                    ["vatRate"] = "23",
                    ["isActive"] = true,
                },
            });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    /// <summary>
    /// Returns once the second posting's backend is blocked by <paramref name="holder"/> (the transaction that holds the balance
    /// row). A posting that ends first is awaited, so its own fault surfaces instead of a bare timeout.
    /// </summary>
    private async Task WaitUntilBlockedByAsync(Task posting, NpgsqlConnection holder)
    {
        var holderPid = await BackendPidAsync(holder);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        try
        {
            await Eventually.UntilAsync<int?>(
                async ct =>
                {
                    if (posting.IsCompleted)
                    {
                        await posting;
                        throw new TimeoutException("The second posting finished without waiting for the first one's balance row.");
                    }

                    return await BackendBlockedByAsync(owner, holderPid);
                },
                pid => pid is not null,
                $"the second posting blocked by backend {holderPid}",
                Ct,
                TestTimeouts.Scaled(TimeSpan.FromSeconds(10)),
                describe: pid => pid is { } seen ? $"last waiter {seen}" : "no waiter");
        }
        catch
        {
            // A posting still running here faults into nobody's await; observe it so the fault is not lost.
            Observe(posting);
            throw;
        }
    }

    /// <summary>Awaits <paramref name="task"/>, or fails once the scaled bound runs out.</summary>
    private static async Task<T> AwaitBounded<T>(Task<T> task, string message)
    {
        try
        {
            return await task.WaitAsync(TestTimeouts.Scaled(TimeSpan.FromSeconds(10)), Ct);
        }
        catch (TimeoutException)
        {
            // The task is still running: observe it so a later fault does not go unobserved.
            Observe(task);
            Assert.Fail(message);
            throw;
        }
    }

    private static void Observe(Task task) =>
        _ = task.ContinueWith(
            static completed => completed.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted,
            TaskScheduler.Default);

    /// <summary>The backend in this database that <c>pg_blocking_pids</c> says is waiting on <paramref name="holderPid"/>.</summary>
    private static async Task<int?> BackendBlockedByAsync(NpgsqlConnection observer, int holderPid)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT a.pid
            FROM pg_stat_activity a
            WHERE a.datname = current_database()
              AND a.pid <> @holder
              AND @holder = ANY(pg_blocking_pids(a.pid))
            LIMIT 1
            """,
            observer);
        command.Parameters.AddWithValue("holder", holderPid);
        var value = await command.ExecuteScalarAsync(Ct);
        return value switch { int pid => pid, long pid => (int)pid, _ => null };
    }

    private static async Task<int> BackendPidAsync(NpgsqlConnection connection)
    {
        await using var command = new NpgsqlCommand("SELECT pg_backend_pid()", connection);
        return await command.ExecuteScalarAsync(Ct) switch { int pid => pid, long pid => (int)pid, var other => throw new InvalidOperationException($"pg_backend_pid returned {other}") };
    }
}
