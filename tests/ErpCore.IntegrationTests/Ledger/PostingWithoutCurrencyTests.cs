using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Payments;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Payments.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Ledger;

/// <summary>
/// The postings a release up to 0.1.6 refused because the stored message lost its currency (GH #1140): the accountant's retry books
/// them. And from now on no refusal is stored without a currency.
/// </summary>
public sealed class PostingWithoutCurrencyTests(PostgresFixture postgres, RefundHost host) : IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Refused_postings_stored_without_a_currency_are_booked_by_the_retry()
    {
        await host.EnsureStartedAsync(postgres);
        await using var company = await OpenAsync(host, "no-currency");
        var sales = company.Sales;
        var today = RefundCompany.Today;

        // The rows are written by this version and then edited: 0.1.6 stored the same payload with "currency": null, as a run of 0.1.6
        // showed. Refuse every posting that needs the receivables or the stock account, so that each kind of event leaves a row with its
        // payload.
        Assert.Equal(
            HttpStatusCode.Created,
            (await sales.PostJsonAsync("/api/ledger/accounts", new { code = "999", name = "Closed", type = "asset", parentCode = (string?)null })).StatusCode);
        var accounts = new Dictionary<string, string>();
        foreach (var role in (await company.ReadAsync("/api/ledger/roles")).EnumerateArray())
        {
            accounts[role.GetProperty("role").GetString()!] = role.GetProperty("accountCode").GetString()!;
        }

        foreach (var role in new[] { "receivables", "inventory" })
        {
            Assert.Equal(HttpStatusCode.OK, (await sales.PutJsonAsync($"/api/ledger/roles/{role}", new { accountCode = "999" })).StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, (await sales.PutJsonAsync("/api/ledger/accounts/999", new { name = "Closed", isActive = false })).StatusCode);

        await sales.TrackedAsync(() => sales.ReceiveAsync(company.Shop, company.Product, 1m, 10.00m));
        await sales.TrackedAsync(async () =>
        {
            var returned = await company.OwedInvoiceAsync();
            var refund = (await CreatedAsync(company.RefundAsync(returned, "100.00", "bank", today.AddDays(-2)))).GetProperty("id").GetGuid();
            await CreatedAsync(company.UndoRefundAsync(refund, today.AddDays(-1)));
            var paid = await company.PaidAsync(await company.InvoiceAsync(), "100.00", today.AddDays(-5));
            await CreatedAsync(company.UndoAsync(paid, today.AddDays(-1)));
        });

        var refused = (await company.ReadAsync("/api/ledger/posting-failures")).EnumerateArray().ToList();
        Assert.Equal(
            [
                "inventory.movement",
                "payments.payment",
                "payments.payment_reversal",
                "payments.refund",
                "payments.refund_reversal",
                "sales.credit_note",
                "sales.invoice",
            ],
            refused.Select(row => row.GetProperty("sourceType").GetString()).Distinct().Order(StringComparer.Ordinal));

        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(sales.Handler.OwnerConnectionString, Ct))
        {
            var damaged = await TestDatabase.ExecuteAsync(
                owner,
                "UPDATE ledger.posting_failures SET " +
                "error_code = CASE WHEN source_type LIKE '%\\_reversal' THEN 'ledger.original_not_booked' ELSE 'ledger.currency_mismatch' END, " +
                "payload = replace(payload::text, '\"currency\": \"PLN\"', '\"currency\": null')::jsonb " +
                $"WHERE tenant_id = '{sales.Tenant.Value}'",
                Ct);
            Assert.Equal(refused.Count, damaged);
            Assert.Equal(
                0,
                await TestDatabase.CountAsync(
                    owner,
                    $"SELECT count(*) FROM ledger.posting_failures WHERE tenant_id = '{sales.Tenant.Value}' AND payload::text LIKE '%PLN%'",
                    Ct));
        }

        foreach (var (role, account) in accounts.Where(entry => entry.Key is "receivables" or "inventory"))
        {
            Assert.Equal(HttpStatusCode.OK, (await sales.PutJsonAsync($"/api/ledger/roles/{role}", new { accountCode = account })).StatusCode);
        }

        // In the order they happened: an undo is booked after what it takes back.
        foreach (var row in refused)
        {
            var retried = await sales.PostJsonAsync($"/api/ledger/posting-failures/{row.GetProperty("id").GetGuid()}/retry", new { });
            Assert.True(
                retried.StatusCode == HttpStatusCode.OK,
                $"{row.GetProperty("sourceType").GetString()} answered {(int)retried.StatusCode}: {await retried.Content.ReadAsStringAsync(Ct)}");
        }

        Assert.Empty((await company.ReadAsync("/api/ledger/posting-failures")).EnumerateArray());
        await using var reader = await TestDatabase.OpenOwnerConnectionAsync(sales.Handler.OwnerConnectionString, Ct);
        Assert.Equal(
            ["PLN"],
            await TestDatabase.StringsAsync(reader, $"SELECT DISTINCT currency FROM ledger.journal_lines WHERE tenant_id = '{sales.Tenant.Value}'", Ct));
    }

    [Fact]
    public async Task The_ledger_stores_no_refusal_for_an_event_without_a_currency()
    {
        await host.EnsureStartedAsync(postgres);
        await using var sales = SalesHarness.OnHost(host.Harness, "no-code");
        await sales.InitializeAsync();
        var moved = Moved(sales, default);

        // The bus sends no such event (MessageRoundTripTests). Run in place it reaches the handler as it is, and there the refusal is
        // not stored: the handler fails, so a message like it would be parked rather than marked handled.
        await using var scope = host.Harness.Factory.Services.CreateAsyncScope();
        var thrown = await Assert.ThrowsAnyAsync<Exception>(
            () => scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(moved, Ct));
        Assert.Contains("A posting without a currency is not stored.", thrown.ToString(), StringComparison.Ordinal);

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(sales.Handler.OwnerConnectionString, Ct);
        Assert.Equal(
            0,
            await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM ledger.posting_failures WHERE source_event_id = '{moved.MovementId}'", Ct));
    }

    [Fact]
    public async Task A_document_is_not_saved_when_its_event_has_no_currency()
    {
        await host.EnsureStartedAsync(postgres);
        await using var sales = SalesHarness.OnHost(host.Harness, "no-code-document");
        await sales.InitializeAsync();

        var thrown = await Assert.ThrowsAnyAsync<Exception>(() => SaveWithEventAsync(sales, "without", Moved(sales, default)));
        Assert.Contains("A currency in a message is its code.", thrown.ToString(), StringComparison.Ordinal);
        await SaveWithEventAsync(sales, "with", Moved(sales, new Currency("PLN")));

        await using var scope = Scope(sales);
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        Assert.Equal(
            ["with"],
            await db.Set<IdempotencyEntry>().Where(entry => entry.Endpoint == Endpoint).Select(entry => entry.Key).ToListAsync(Ct));
    }

    private const string Endpoint = "outbox-test";

    private StockMoved Moved(SalesHarness sales, Currency currency) => new(
        Guid.CreateVersion7(),
        sales.Tenant,
        Guid.CreateVersion7(),
        StockMovementKinds.Receipt,
        Guid.CreateVersion7(),
        Guid.CreateVersion7(),
        1m,
        new Money(10m, currency),
        host.Harness.Clock.UtcNow,
        SourceKey: null,
        ActorUserId: null);

    private AsyncServiceScope Scope(SalesHarness sales)
    {
        var scope = host.Harness.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = sales.Tenant;
        return scope;
    }

    /// <summary>What a document service does: its row and its event in one transaction, committed by the outbox.</summary>
    private async Task SaveWithEventAsync(SalesHarness sales, string key, StockMoved moved)
    {
        await using var scope = Scope(sales);
        var outbox = scope.ServiceProvider.GetRequiredService<IDbContextOutbox<PaymentsDbContext>>();
        await using var transaction = await outbox.DbContext.Database.BeginTransactionAsync(Ct);
        outbox.DbContext.Add(IdempotencyEntry.Answered(sales.Tenant, userId: null, key, Endpoint, 201, "{}", host.Harness.Clock.UtcNow));
        // The row is written before the event is published, so only the rollback can take it back.
        await outbox.DbContext.SaveChangesAsync(Ct);
        await outbox.PublishAsync(moved);
        await outbox.SaveChangesAndFlushMessagesAsync(Ct);
    }
}
