using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Wolverine;

namespace ErpCore.IntegrationTests.Ledger;

/// <summary>
/// A new Azerbaijani company gets its chart from templates/charts-of-accounts/az.json at its first posting. The MF chart keeps cash
/// on 221 Kassa and bank on 223 Bank hesablaşma hesabları, so the first cash and bank payments must be debited there, not to the
/// intangible-asset accounts 101 and 103 the placeholder once named.
/// </summary>
public sealed class LedgerChartTemplateTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "ledger-chart-az");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task An_azerbaijani_company_posts_cash_and_bank_to_the_official_accounts()
    {
        var company = await _sales.Handler.SignUpAsync(
            $"az-{Guid.NewGuid():N}@example.com", "Azerbaijan LLC", country: "AZ", currency: "AZN");

        var amount = new Money(50.00m, new Currency("AZN"));
        var cash = new PaymentRecorded(Guid.CreateVersion7(), company, Guid.CreateVersion7(), new DateOnly(2026, 12, 10), "cash", amount, null);
        var bank = new PaymentRecorded(Guid.CreateVersion7(), company, Guid.CreateVersion7(), new DateOnly(2026, 12, 10), "bank", amount, null);
        var card = new PaymentRecorded(Guid.CreateVersion7(), company, Guid.CreateVersion7(), new DateOnly(2026, 12, 10), "card", amount, null);
        var cashBack = new PaymentRefunded(Guid.CreateVersion7(), company, Guid.CreateVersion7(), new DateOnly(2026, 12, 10), "cash", amount, Guid.CreateVersion7());
        var cardBack = new PaymentRefunded(Guid.CreateVersion7(), company, Guid.CreateVersion7(), new DateOnly(2026, 12, 10), "card", amount, Guid.CreateVersion7());

        await using (var scope = _sales.Handler.Factory.Services.CreateAsyncScope())
        {
            var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
            await bus.InvokeAsync(cash, Ct);
            await bus.InvokeAsync(bank, Ct);
            await bus.InvokeAsync(card, Ct);
            await bus.InvokeAsync(cashBack, Ct);
            await bus.InvokeAsync(cardBack, Ct);
        }

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);

        Assert.Equal(new Dictionary<string, decimal> { ["221"] = 50.00m, ["211"] = -50.00m }, await LinesAsync(owner, company, cash.PaymentId));
        Assert.Equal(new Dictionary<string, decimal> { ["223"] = 50.00m, ["211"] = -50.00m }, await LinesAsync(owner, company, bank.PaymentId));
        Assert.Equal(new Dictionary<string, decimal> { ["223"] = 50.00m, ["211"] = -50.00m }, await LinesAsync(owner, company, card.PaymentId));
        Assert.Equal(new Dictionary<string, decimal> { ["211"] = 50.00m, ["221"] = -50.00m }, await LinesAsync(owner, company, cashBack.RefundId));
        Assert.Equal(new Dictionary<string, decimal> { ["211"] = 50.00m, ["223"] = -50.00m }, await LinesAsync(owner, company, cardBack.RefundId));

        var roles = await PairsAsync(owner, "SELECT role, account_code FROM ledger.account_roles WHERE tenant_id = @tenant AND role IN ('cash', 'bank')", company);
        Assert.Equal("221", roles["cash"]);
        Assert.Equal("223", roles["bank"]);

        var accounts = await PairsAsync(owner, "SELECT code, code FROM ledger.accounts WHERE tenant_id = @tenant", company);
        Assert.Contains("221", accounts.Keys);
        Assert.Contains("223", accounts.Keys);
    }

    private static async Task<Dictionary<string, decimal>> LinesAsync(NpgsqlConnection owner, TenantId company, Guid paymentId)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT l.account_code, l.debit, l.credit
            FROM ledger.journal_lines l
            JOIN ledger.journal_entries e ON e.id = l.entry_id
            WHERE e.tenant_id = @tenant AND e.source_event_id = @event
            """,
            owner);
        command.Parameters.AddWithValue("tenant", company.Value);
        command.Parameters.AddWithValue("event", paymentId);
        var perAccount = new Dictionary<string, decimal>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            perAccount[reader.GetString(0)] = reader.GetDecimal(1) - reader.GetDecimal(2);
        }

        return perAccount;
    }

    private static async Task<Dictionary<string, string>> PairsAsync(NpgsqlConnection owner, string sql, TenantId company)
    {
        await using var command = new NpgsqlCommand(sql, owner);
        command.Parameters.AddWithValue("tenant", company.Value);
        var pairs = new Dictionary<string, string>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            pairs[reader.GetString(0)] = reader.GetString(1);
        }

        return pairs;
    }
}
