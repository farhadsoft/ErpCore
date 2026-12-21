using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Wolverine;

namespace ErpCore.IntegrationTests.Ledger;

/// <summary>
/// A handler runs in the company of its message, never in whatever the caller happened to hold: this invokes an invoice event for a
/// second company from a scope that has no company at all, and the entry must appear under the message's company. Removing the
/// middleware's assignment makes the insert fail the row-level policy, which is the mutation this test exists for.
/// </summary>
public sealed class LedgerTenantTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "ledger-tenant");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task The_handler_posts_in_the_company_of_the_message()
    {
        // A second, real company: the ledger needs its country to pick a chart. The caller below is never signed into it.
        var other = await _sales.Handler.SignUpAsync($"other-{Guid.NewGuid():N}@example.com", "Other");

        var currency = new Currency("PLN");
        var posted = new SalesInvoicePosted(
            Guid.CreateVersion7(),
            other,
            "FV/2026/0098",
            new DateOnly(2026, 11, 28),
            Guid.CreateVersion7(),
            new Money(100.00m, currency),
            new Money(23.00m, currency),
            new Money(123.00m, currency),
            [new SalesPostingLine("goods", "23", new Money(100.00m, currency), new Money(23.00m, currency))],
            Money.Zero(currency),
            null);

        await using (var scope = _sales.Handler.Factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(posted, Ct);
        }

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var command = new NpgsqlCommand(
            "SELECT tenant_id FROM ledger.journal_entries WHERE source_event_id = @event",
            owner);
        command.Parameters.AddWithValue("event", posted.InvoiceId);
        var tenants = new List<Guid>();
        await using (var reader = await command.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                tenants.Add(reader.GetGuid(0));
            }
        }

        Assert.Equal([other.Value], tenants);
    }
}
