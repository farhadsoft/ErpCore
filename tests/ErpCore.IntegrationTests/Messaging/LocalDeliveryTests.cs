using System.Net;
using System.Text.Json;
using ErpCore.IntegrationTests.Sales;
using Npgsql;

namespace ErpCore.IntegrationTests.Messaging;

/// <summary>
/// A published business event has to reach the handler that consumes it without any wiring in the test: the host publishes
/// <c>SalesInvoicePosted</c> into the outbox, Wolverine routes it to the ledger handler, and the handler writes a journal entry. The
/// <see cref="Inventory.StockMovedOutboxTests"/> class proves the outbox rows; this one proves delivery.
/// </summary>
public sealed class LocalDeliveryTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "local-delivery");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task A_published_invoice_event_reaches_the_ledger_handler()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 10m, 10.00m);

        var invoice = await _sales.DraftAsync(customer, warehouse, product, 3m, 20.00m);
        HttpResponseMessage? posted = null;

        // The session returns at its bound instead of throwing, so a break in delivery fails below with what the messaging
        // runtime left behind rather than with a bare timeout.
        await _sales.TrackedAsync(async () => posted = await _sales.PostAsync(invoice), assertOnTimeout: false);
        Assert.Equal(HttpStatusCode.OK, posted!.StatusCode);

        // The handler runs on the listener, not in the request: the tracked session ended once it had written the entry.
        long entries;
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            await using var command = new NpgsqlCommand(
                "SELECT count(*) FROM ledger.journal_entries WHERE tenant_id = @tenant AND source_event_id = @event",
                owner);
            command.Parameters.AddWithValue("tenant", _sales.Tenant.Value);
            command.Parameters.AddWithValue("event", invoice);
            entries = (long)(await command.ExecuteScalarAsync(Ct))!;
        }

        Assert.True(entries == 1, $"expected one journal entry for invoice {invoice}, got {entries}. {await DiagnosticsAsync()}");
    }

    [Fact]
    public async Task The_readiness_endpoint_reports_the_dead_letter_check()
    {
        // /health runs every readiness check, the dead-letter one included: a fresh instance has nothing parked, so it answers
        // Healthily rather than failing the probe (which a broken query would do).
        var response = await _sales.Handler.Client.GetAsync("/health", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("Healthy", document.RootElement.GetProperty("status").GetString());
        var deadLetters = document.RootElement.GetProperty("checks").EnumerateArray()
            .Single(check => check.GetProperty("name").GetString() == "dead_letters");
        Assert.Equal(0, deadLetters.GetProperty("data").GetProperty("count").GetInt64());
    }

    [Fact]
    public async Task The_health_endpoint_counts_parked_messages()
    {
        // One synthetic parked row: the readiness check counts the table, so /health must degrade and name the count in its JSON
        // body. The row is removed again, so the next test sees the empty queue it expects.
        var id = Guid.NewGuid();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using (var insert = new NpgsqlCommand(
            "INSERT INTO wolverine.wolverine_dead_letters (id, body, message_type, received_at, exception_type, exception_message, replayable) " +
            "VALUES (@id, @body, @type, @receivedAt, @exceptionType, @exceptionMessage, false)",
            owner))
        {
            insert.Parameters.AddWithValue("id", id);
            insert.Parameters.AddWithValue("body", Array.Empty<byte>());
            insert.Parameters.AddWithValue("type", "ErpCore.IntegrationTests.SyntheticMessage");
            insert.Parameters.AddWithValue("receivedAt", "local-delivery-tests");
            insert.Parameters.AddWithValue("exceptionType", "SyntheticException");
            insert.Parameters.AddWithValue("exceptionMessage", "A synthetic parked message for the health test.");
            await insert.ExecuteNonQueryAsync(Ct);
        }

        try
        {
            var response = await _sales.Handler.Client.GetAsync("/health", Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
            Assert.Equal("Degraded", document.RootElement.GetProperty("status").GetString());
            var deadLetters = document.RootElement.GetProperty("checks").EnumerateArray()
                .Single(check => check.GetProperty("name").GetString() == "dead_letters");
            Assert.Equal(1, deadLetters.GetProperty("data").GetProperty("count").GetInt64());
        }
        finally
        {
            await using var delete = new NpgsqlCommand("DELETE FROM wolverine.wolverine_dead_letters WHERE id = @id", owner);
            delete.Parameters.AddWithValue("id", id);
            await delete.ExecuteNonQueryAsync(Ct);
        }
    }

    /// <summary>What the messaging runtime left behind, so a failure names the state instead of only the symptom.</summary>
    private async Task<string> DiagnosticsAsync()
    {
        try
        {
            await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
            var envelopes = await TestDatabase.StringsAsync(
                owner,
                "SELECT to_jsonb(e)::text FROM wolverine.wolverine_incoming_envelopes e",
                Ct);
            var assignments = await TestDatabase.StringsAsync(
                owner,
                "SELECT to_jsonb(a)::text FROM wolverine.wolverine_node_assignments a",
                Ct);
            var deadLetters = await TestDatabase.StringsAsync(
                owner,
                "SELECT exception_type || ': ' || exception_message FROM wolverine.wolverine_dead_letters",
                Ct);

            return $"incoming envelopes: [{string.Join(" | ", envelopes)}]; node assignments: [{string.Join(" | ", assignments)}]; " +
                   $"dead letters: [{string.Join(" | ", deadLetters)}]";
        }
        catch (Exception error)
        {
            return $"diagnostics unavailable: {error.Message}";
        }
    }
}
