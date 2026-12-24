using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using ErpCore.IntegrationTests.Sales;
using Npgsql;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// A payment recorded with an <c>Idempotency-Key</c> is recorded once: a repeat of the key replays the first status, body and
/// <c>Idempotent-Replay</c> header without touching the ledger again, a repeat while the first is still running is
/// <c>idempotency.in_progress</c>, a key older than 24 hours is forgotten, and the key space is per company. The key is held by a
/// session lock on the command's connection while it runs, and that lock never outlives the request.
/// </summary>
public sealed class IdempotencyTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "idempotency");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task The_same_key_twice_records_one_payment_and_replays_the_first_answer()
    {
        var invoice = await PostedInvoiceAsync();
        var key = Guid.NewGuid().ToString();

        var first = await RecordAsync(invoice, "10.00", key);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.False(first.Headers.TryGetValues("Idempotent-Replay", out _));
        var body = await first.Content.ReadAsStringAsync(Ct);

        var repeat = await RecordAsync(invoice, "10.00", key);

        Assert.Equal(HttpStatusCode.Created, repeat.StatusCode);
        Assert.Equal("true", Assert.Single(repeat.Headers.GetValues("Idempotent-Replay")));
        Assert.Equal(body, await repeat.Content.ReadAsStringAsync(Ct));
        Assert.Equal(1, await PaymentCountAsync(invoice));
    }

    [Fact]
    public async Task A_different_key_records_a_second_payment_bounded_by_the_outstanding_amount()
    {
        var invoice = await PostedInvoiceAsync();
        Assert.Equal(HttpStatusCode.Created, (await RecordAsync(invoice, "10.00", Guid.NewGuid().ToString())).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await RecordAsync(invoice, "10.00", Guid.NewGuid().ToString())).StatusCode);

        // The invoice owes 73.80; 53.80 left after the two payments, so a third one over it is refused as before.
        var refused = await RecordAsync(invoice, "60.00", Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync(Ct));
        Assert.Equal("payments.exceeds_outstanding", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(2, await PaymentCountAsync(invoice));
    }

    [Fact]
    public async Task A_refused_future_date_is_replayed_and_a_corrected_date_needs_a_new_key()
    {
        var invoice = await PostedInvoiceAsync();
        var key = Guid.NewGuid().ToString();
        var tomorrow = _sales.TodayPlus(1);

        var refused = await RecordAsync(invoice, "10.00", key, tomorrow);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.False(refused.Headers.TryGetValues("Idempotent-Replay", out _));
        Assert.Equal("payments.date_future", await SalesHarness.CodeOf(refused));

        var repeat = await RecordAsync(invoice, "10.00", key, tomorrow);
        Assert.Equal(HttpStatusCode.BadRequest, repeat.StatusCode);
        Assert.Equal("true", Assert.Single(repeat.Headers.GetValues("Idempotent-Replay")));
        Assert.Equal("payments.date_future", await SalesHarness.CodeOf(repeat));
        Assert.Equal(0, await PaymentCountAsync(invoice));

        var corrected = await RecordAsync(invoice, "10.00", Guid.NewGuid().ToString(), _sales.Today);
        Assert.Equal(HttpStatusCode.Created, corrected.StatusCode);
        Assert.Equal(1, await PaymentCountAsync(invoice));
    }

    [Fact]
    public async Task A_claim_the_previous_version_left_without_an_answer_is_in_progress()
    {
        var invoice = await PostedInvoiceAsync();
        var key = Guid.NewGuid().ToString();

        // The row an earlier version wrote while a command ran: the claim exists and no answer was ever written to it.
        await using (var owner = new NpgsqlConnection(_sales.Handler.OwnerConnectionString))
        {
            await owner.OpenAsync(Ct);
            await TestDatabase.ExecuteAsync(
                owner,
                $"""
                 INSERT INTO payments.idempotency_keys (id, tenant_id, key, endpoint, created_at)
                 VALUES (gen_random_uuid(), '{_sales.Tenant.Value}', '{key}', 'POST /api/payments/payments', now())
                 """,
                Ct);
        }

        var refused = await RecordAsync(invoice, "10.00", key);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync(Ct));
        Assert.Equal("idempotency.in_progress", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(0, await PaymentCountAsync(invoice));
    }

    [Fact]
    public async Task A_command_that_committed_without_completing_its_key_is_never_repeated()
    {
        var invoice = await PostedInvoiceAsync();
        var key = Guid.NewGuid().ToString();

        // What an earlier version left when its process died between the command's commit and the completion of the key: the
        // claim is there, the answer is not, and the lifetime has run out. The payment may already exist, so running it again would
        // pay twice.
        await using (var owner = new NpgsqlConnection(_sales.Handler.OwnerConnectionString))
        {
            await owner.OpenAsync(Ct);
            await TestDatabase.ExecuteAsync(
                owner,
                $"""
                 INSERT INTO payments.idempotency_keys (id, tenant_id, key, endpoint, status, body, created_at)
                 VALUES (gen_random_uuid(), '{_sales.Tenant.Value}', '{key}', 'POST /api/payments/payments', NULL, NULL, now() - interval '25 hours')
                 """,
                Ct);
        }

        var retry = await RecordAsync(invoice, "10.00", key);

        Assert.Equal(HttpStatusCode.Conflict, retry.StatusCode);
        using var problem = JsonDocument.Parse(await retry.Content.ReadAsStringAsync(Ct));
        Assert.Equal("idempotency.in_progress", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(0, await PaymentCountAsync(invoice));

        // The sweep must leave that row and report it: deleting it would re-arm the double payment.
        var swept = await new IdempotencySweeper("payments", postgres.AppConnectionString).SweepAsync(Ct);
        Assert.Equal(0, swept.Deleted);
        Assert.Equal(1, swept.Stuck);
        Assert.Equal(HttpStatusCode.Conflict, (await RecordAsync(invoice, "10.00", key)).StatusCode);
        Assert.Equal(0, await PaymentCountAsync(invoice));
    }

    [Fact]
    public async Task A_command_that_threw_forgets_its_key_so_the_retry_runs()
    {
        var invoice = await PostedInvoiceAsync();
        var key = Guid.NewGuid().ToString();
        await using var foreign = await ForeignKeyLockAsync();

        await using var owner = new NpgsqlConnection(_sales.Handler.OwnerConnectionString);
        await owner.OpenAsync(Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            """
            CREATE FUNCTION test_fail_payment() RETURNS trigger AS $$
            BEGIN RAISE EXCEPTION 'fault injection: the payment cannot be saved'; END;
            $$ LANGUAGE plpgsql;
            CREATE TRIGGER test_fail_payment BEFORE INSERT ON payments.payments
              FOR EACH ROW EXECUTE FUNCTION test_fail_payment();
            """,
            Ct);
        HttpResponseMessage failed;
        try
        {
            failed = await RecordAsync(invoice, "10.00", key);
        }
        finally
        {
            await TestDatabase.ExecuteAsync(
                owner,
                "DROP TRIGGER IF EXISTS test_fail_payment ON payments.payments; DROP FUNCTION IF EXISTS test_fail_payment();",
                Ct);
        }

        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);

        // The command rolled back with its key row, and the request gave its lock back: no row and no lock is left behind.
        Assert.Equal(0, await KeyLocksAsync(key));
        Assert.Equal(0, await KeyRowsAsync(key));

        // The command never committed, so its key is free: the same key must run it, not answer in progress.
        var retry = await RecordAsync(invoice, "10.00", key);

        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Assert.False(retry.Headers.TryGetValues("Idempotent-Replay", out _));
        Assert.Equal(1, await PaymentCountAsync(invoice));
    }

    [Fact]
    public async Task A_repeat_while_the_first_holds_the_key_is_in_progress()
    {
        var invoice = await PostedInvoiceAsync();
        var key = Guid.NewGuid().ToString();

        // The test holds the invoice's receivable lock, so the first request waits inside its transaction, holding the key.
        await using var owner = new NpgsqlConnection(_sales.Handler.OwnerConnectionString);
        await owner.OpenAsync(Ct);
        await TestDatabase.ExecuteAsync(owner, $"SELECT pg_advisory_lock(hashtext('{ReceivableLock.Key(invoice)}'))", Ct);
        var first = RecordAsync(invoice, "10.00", key);
        await WaitingOnReceivableAsync(invoice);

        var repeat = await RecordAsync(invoice, "10.00", key);

        Assert.Equal(HttpStatusCode.Conflict, repeat.StatusCode);
        using (var problem = JsonDocument.Parse(await repeat.Content.ReadAsStringAsync(Ct)))
        {
            Assert.Equal("idempotency.in_progress", problem.RootElement.GetProperty("code").GetString());
        }

        await TestDatabase.ExecuteAsync(owner, $"SELECT pg_advisory_unlock(hashtext('{ReceivableLock.Key(invoice)}'))", Ct);
        Assert.Equal(HttpStatusCode.Created, (await first).StatusCode);

        var replay = await RecordAsync(invoice, "10.00", key);
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotent-Replay")));
        Assert.Equal(1, await PaymentCountAsync(invoice));
    }

    [Fact]
    public async Task Another_tests_waiting_lock_does_not_send_the_repeat_before_the_first_holds_the_key()
    {
        // The wait once ended on any queued advisory lock of the shared server. With another test's waiter queued, the repeat
        // went out before the first request held the key, took the key itself, queued behind the receivable lock and answered 500 when
        // its command timed out after 30 s. A waiter of this test's own stands in for that other test.
        var invoice = await PostedInvoiceAsync();
        var key = Guid.NewGuid().ToString();
        await using var foreignHolder = new NpgsqlConnection(_sales.Handler.OwnerConnectionString);
        await foreignHolder.OpenAsync(Ct);
        await TestDatabase.ExecuteAsync(foreignHolder, "SELECT pg_advisory_lock(239239)", Ct);
        await using var foreignWaiter = new NpgsqlConnection(
            new NpgsqlConnectionStringBuilder(_sales.Handler.OwnerConnectionString) { CommandTimeout = 0 }.ConnectionString);
        await foreignWaiter.OpenAsync(Ct);
        var foreignWait = TestDatabase.ExecuteAsync(foreignWaiter, "SELECT pg_advisory_lock(239239)", Ct);
        try
        {
            await using var owner = new NpgsqlConnection(_sales.Handler.OwnerConnectionString);
            await owner.OpenAsync(Ct);
            await Eventually.UntilAsync(
                token => TestDatabase.CountAsync(owner, $"SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND objsubid = 1 AND objid = 239239 AND NOT granted AND {TestDatabase.InThisDatabase}", token),
                waiting => waiting > 0,
                "the other test's waiter",
                Ct);

            await TestDatabase.ExecuteAsync(owner, $"SELECT pg_advisory_lock(hashtext('{ReceivableLock.Key(invoice)}'))", Ct);

            // No payment has been sent yet, so nothing waits for this invoice: the other test's waiter must not end the wait.
            await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => WaitingOnReceivableAsync(invoice, TimeSpan.FromSeconds(1)));

            var first = RecordAsync(invoice, "10.00", key);
            await WaitingOnReceivableAsync(invoice);
            var repeat = await RecordAsync(invoice, "10.00", key);

            await TestDatabase.ExecuteAsync(owner, $"SELECT pg_advisory_unlock(hashtext('{ReceivableLock.Key(invoice)}'))", Ct);
            Assert.Equal(HttpStatusCode.Conflict, repeat.StatusCode);
            Assert.Equal(HttpStatusCode.Created, (await first).StatusCode);
        }
        finally
        {
            // Released before the connections close: closing the waiter while it still waits would block for good.
            await TestDatabase.ExecuteAsync(foreignHolder, "SELECT pg_advisory_unlock(239239)", Ct);
            await foreignWait;
        }
    }

    [Fact]
    public async Task A_cancelled_command_releases_its_key()
    {
        var invoice = await PostedInvoiceAsync();
        var key = Guid.NewGuid().ToString();
        await using var foreign = await ForeignKeyLockAsync();
        await using var owner = new NpgsqlConnection(_sales.Handler.OwnerConnectionString);
        await owner.OpenAsync(Ct);
        await TestDatabase.ExecuteAsync(owner, $"SELECT pg_advisory_lock(hashtext('{ReceivableLock.Key(invoice)}'))", Ct);

        // The client gives up while the command waits for the receivable lock inside its transaction.
        using var abandon = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/payments/payments")
        {
            Content = JsonContent.Create(new { invoiceId = invoice, amount = "10.00", method = "bank", paymentDate = Today }),
        };
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(_sales.Client));
        request.Headers.Add("Idempotency-Key", key);
        var first = _sales.Client.SendAsync(request, abandon.Token);
        await WaitingOnReceivableAsync(invoice);
        Assert.Equal(1, await KeyLocksAsync(key));
        var holder = await TestDatabase.CountAsync(owner, $"SELECT pid::bigint {KeyLockWhere(key)}", Ct);

        await abandon.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);

        // The request's own session gives the lock back before it closes. Waiting for "no lock" alone would also pass on a leak: the
        // pooled connection keeps a session lock until its next user's reset, and any context of the host may be that user. So the
        // wait also ends once the holder has closed (idle, out of its transaction, its last statement the company reset that runs on
        // close), and the lock must be gone by then.
        var released = await Eventually.UntilAsync(
            _ => ReleasedAsync(owner, holder, key),
            state => state.Locks == 0 || state.HolderClosed,
            "the cancelled request's key lock",
            Ct,
            TestTimeouts.Scaled(TimeSpan.FromSeconds(5)));
        Assert.Equal(0, released.Locks);
        await TestDatabase.ExecuteAsync(owner, $"SELECT pg_advisory_unlock(hashtext('{ReceivableLock.Key(invoice)}'))", Ct);

        var retry = await RecordAsync(invoice, "10.00", key);

        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Assert.False(retry.Headers.TryGetValues("Idempotent-Replay", out _));
        Assert.Equal(1, await PaymentCountAsync(invoice));
    }

    [Fact]
    public async Task An_expired_key_runs_the_command_again()
    {
        var invoice = await PostedInvoiceAsync();
        var key = Guid.NewGuid().ToString();

        await using (var owner = new NpgsqlConnection(_sales.Handler.OwnerConnectionString))
        {
            await owner.OpenAsync(Ct);
            await TestDatabase.ExecuteAsync(
                owner,
                $$"""
                 INSERT INTO payments.idempotency_keys (id, tenant_id, key, endpoint, status, body, created_at)
                 VALUES (gen_random_uuid(), '{{_sales.Tenant.Value}}', '{{key}}', 'POST /api/payments/payments', 201, '{}', now() - interval '25 hours')
                 """,
                Ct);
        }

        var recorded = await RecordAsync(invoice, "10.00", key);

        Assert.Equal(HttpStatusCode.Created, recorded.StatusCode);
        Assert.False(recorded.Headers.TryGetValues("Idempotent-Replay", out _));
        Assert.Equal(1, await PaymentCountAsync(invoice));
    }

    [Fact]
    public async Task The_same_key_in_another_company_is_independent()
    {
        var invoice = await PostedInvoiceAsync();
        var key = Guid.NewGuid().ToString();
        Assert.Equal(HttpStatusCode.Created, (await RecordAsync(invoice, "10.00", key)).StatusCode);

        // A second company on the same database: its own table rows, so the key means nothing there.
        await using var other = new SalesHarness(postgres, "idempotency-other");
        await other.InitializeAsync();
        var otherInvoice = await PostedInvoiceAsync(other);
        var recorded = await BffHarness.PostJsonAsync(
            other.Client,
            "/api/payments/payments",
            new { invoiceId = otherInvoice, amount = "10.00", method = "bank", paymentDate = Today },
            new Dictionary<string, string> { ["Idempotency-Key"] = key });

        Assert.Equal(HttpStatusCode.Created, recorded.StatusCode);
        Assert.False(recorded.Headers.TryGetValues("Idempotent-Replay", out _));
    }

    /// <summary>
    /// A remembered answer can hold personal data (a buyer in an invoice body), and no audit row copies it: the sweep is what erases it,
    /// at most a sweep interval after its 24 hours, in every module that keeps keys.
    /// </summary>
    [Theory]
    [InlineData("payments")]
    [InlineData("sales")]
    [InlineData("inventory")]
    public async Task The_sweep_deletes_an_expired_answer_and_keeps_a_fresh_one(string schema)
    {
        var (expired, fresh) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await using var owner = new NpgsqlConnection(postgres.MigrationsConnectionString);
        await owner.OpenAsync(Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $$"""
             INSERT INTO {{schema}}.idempotency_keys (id, tenant_id, key, endpoint, status, body, created_at) VALUES
               ('{{expired}}', '{{_sales.Tenant.Value}}', '{{expired}}', 'POST /x', 201, '{"buyer":"subject@ex.com"}', now() - interval '25 hours'),
               ('{{fresh}}', '{{_sales.Tenant.Value}}', '{{fresh}}', 'POST /x', 201, '{"buyer":"subject@ex.com"}', now() - interval '1 hour')
             """,
            Ct);

        var swept = await new IdempotencySweeper(schema, postgres.AppConnectionString).SweepAsync(Ct);

        Assert.True(swept.Deleted >= 1);
        Assert.Equal(0, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM {schema}.idempotency_keys WHERE id = '{expired}'", Ct));
        Assert.Equal(1, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM {schema}.idempotency_keys WHERE id = '{fresh}'", Ct));
    }

    /// <summary>
    /// The sweep runs as the app role through a function whose owner can only see and delete expired rows: it cannot log in, does
    /// not bypass row-level security, and nobody but the app role may call it.
    /// </summary>
    [Theory]
    [InlineData("payments")]
    [InlineData("sales")]
    [InlineData("inventory")]
    public async Task The_sweep_function_runs_as_a_narrow_role_that_only_the_app_may_call(string schema)
    {
        await using var owner = new NpgsqlConnection(postgres.MigrationsConnectionString);
        await owner.OpenAsync(Ct);

        Assert.Equal(1, await TestDatabase.CountAsync(
            owner,
            $"""
             SELECT count(*) FROM pg_proc p JOIN pg_roles r ON r.oid = p.proowner
             WHERE p.oid = '{schema}.sweep_idempotency_keys()'::regprocedure AND p.prosecdef
               AND r.rolname = 'erpcore_idempotency_sweeper' AND NOT r.rolcanlogin AND NOT r.rolsuper AND NOT r.rolbypassrls
             """,
            Ct));
        Assert.Equal(0, await TestDatabase.CountAsync(
            owner,
            $"SELECT count(*) FROM pg_proc WHERE oid = '{schema}.sweep_idempotency_keys()'::regprocedure AND has_function_privilege('public', oid, 'EXECUTE')",
            Ct));
        Assert.Equal(0, await TestDatabase.CountAsync(
            owner,
            "SELECT count(*) FROM pg_roles WHERE pg_has_role(rolname, 'erpcore_idempotency_sweeper', 'MEMBER') AND rolname <> 'erpcore_idempotency_sweeper' AND NOT rolsuper",
            Ct));
        Assert.Equal(0, await TestDatabase.CountAsync(
            owner,
            $"SELECT count(*) WHERE has_table_privilege('erpcore_idempotency_sweeper', '{schema}.idempotency_keys', 'INSERT, UPDATE, TRUNCATE')",
            Ct));
    }

    private static string Today =>
        DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private Task<HttpResponseMessage> RecordAsync(Guid invoice, string amount, string key, string? paymentDate = null) =>
        BffHarness.PostJsonAsync(
            _sales.Client,
            "/api/payments/payments",
            new { invoiceId = invoice, amount, method = "bank", paymentDate = paymentDate ?? Today },
            new Dictionary<string, string> { ["Idempotency-Key"] = key });

    private async Task<long> PaymentCountAsync(Guid invoice)
    {
        await using var owner = new NpgsqlConnection(_sales.Handler.OwnerConnectionString);
        await owner.OpenAsync(Ct);
        return await TestDatabase.CountAsync(
            owner,
            $"SELECT count(*) FROM payments.payments WHERE tenant_id = '{_sales.Tenant.Value}' AND invoice_id = '{invoice}'",
            Ct);
    }

    private async Task<long> KeyRowsAsync(string key)
    {
        await using var owner = new NpgsqlConnection(_sales.Handler.OwnerConnectionString);
        await owner.OpenAsync(Ct);
        return await TestDatabase.CountAsync(
            owner,
            $"SELECT count(*) FROM payments.idempotency_keys WHERE tenant_id = '{_sales.Tenant.Value}' AND key = '{key}'",
            Ct);
    }

    /// <summary>
    /// A payments key lock of another request, held by its own session until disposed: test classes and CI shards share one server, so
    /// another test's keyed payment may hold one while this test counts its own. Unpooled, so disposing it closes the session
    /// and the lock with it: a pooled session would keep the lock until its next use, where other tests' server-wide counts would see it.
    /// </summary>
    private async Task<NpgsqlConnection> ForeignKeyLockAsync()
    {
        var foreign = new NpgsqlConnection(
            new NpgsqlConnectionStringBuilder(_sales.Handler.OwnerConnectionString) { Pooling = false }.ConnectionString);
        await foreign.OpenAsync(Ct);
        await TestDatabase.ExecuteAsync(
            foreign,
            $"SELECT pg_advisory_lock(hashtext('{IdempotencyLock.ClassText("payments")}'), hashtext('another test|{Guid.NewGuid()}'))",
            Ct);
        return foreign;
    }

    /// <summary>
    /// This key's lock in <c>pg_locks</c>, the server's view of every session, in this class's database. Only this key's: other
    /// requests' payments key locks may be held at the same time; only this database's: test classes and CI shards share the
    /// server, and another class's database can hold a lock with the same numbers.
    /// </summary>
    private string KeyLockWhere(string key) =>
        $"FROM pg_locks WHERE locktype = 'advisory' AND objsubid = 2 AND classid = hashtext('{IdempotencyLock.ClassText("payments")}')::oid " +
        $"AND objid = hashtext('{IdempotencyLock.Resource(_sales.Tenant, PaymentsEndpoint, key)}')::oid AND {TestDatabase.InThisDatabase}";

    /// <summary>The endpoint part of a payment key's lock, as the idempotency filter names it.</summary>
    private const string PaymentsEndpoint = "POST /api/payments/payments";

    /// <summary>
    /// This key's locks held anywhere on the server: a pooled connection that kept a leaked lock would re-take it as its own, so only the
    /// server's view shows a leak.
    /// </summary>
    private async Task<long> KeyLocksAsync(string key)
    {
        await using var owner = new NpgsqlConnection(_sales.Handler.OwnerConnectionString);
        await owner.OpenAsync(Ct);
        return await TestDatabase.CountAsync(owner, $"SELECT count(*) {KeyLockWhere(key)}", Ct);
    }

    /// <summary>The key's locks left, and whether the session that held it has closed: idle, out of a transaction, last statement the reset.</summary>
    private async Task<(long Locks, bool HolderClosed)> ReleasedAsync(NpgsqlConnection owner, long holder, string key)
    {
        await using var command = new NpgsqlCommand(
            $"""
             SELECT (SELECT count(*) {KeyLockWhere(key)}),
                    EXISTS (SELECT 1 FROM pg_stat_activity
                            WHERE pid = @holder AND state = 'idle' AND xact_start IS NULL AND query LIKE 'SELECT set_config(''app.tenant_id''%')
             """,
            owner);
        command.Parameters.AddWithValue("holder", (int) holder);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        await reader.ReadAsync(Ct);
        return (reader.GetInt64(0), reader.GetBoolean(1));
    }

    /// <summary>
    /// Waits until a request queues for this invoice's receivable lock. Any other waiting advisory lock on the shared server (another
    /// test's) must not end the wait, or the test would read the key lock before the request has taken it.
    /// </summary>
    private async Task WaitingOnReceivableAsync(Guid invoice, TimeSpan? timeout = null)
    {
        await using var owner = new NpgsqlConnection(_sales.Handler.OwnerConnectionString);
        await owner.OpenAsync(Ct);
        var key = $"hashtext('{ReceivableLock.Key(invoice)}')::bigint";
        await Eventually.UntilAsync(
            token => TestDatabase.CountAsync(
                owner,
                $"SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND objsubid = 1 AND NOT granted AND {TestDatabase.InThisDatabase} " +
                $"AND classid::bigint = (({key} >> 32) & 4294967295) AND objid::bigint = ({key} & 4294967295)",
                token),
            waiting => waiting > 0,
            "a payment waiting for the receivable lock",
            Ct,
            timeout);
    }

    private static async Task<Guid> PostedInvoiceAsync(SalesHarness? harness = null)
    {
        var sales = harness ?? throw new InvalidOperationException("A harness is required.");
        var warehouse = await sales.CreateWarehouseAsync();
        var customer = await sales.CreateCustomerAsync();
        var product = await sales.CreateProductAsync();
        await sales.ReceiveAsync(warehouse, product, 10m, 10.00m);
        var invoice = await sales.DraftAsync(customer, warehouse, product, 3m, 20.00m);
        await sales.PostAndReadAsync(invoice);
        return invoice;
    }

    private Task<Guid> PostedInvoiceAsync() => PostedInvoiceAsync(_sales);
}
