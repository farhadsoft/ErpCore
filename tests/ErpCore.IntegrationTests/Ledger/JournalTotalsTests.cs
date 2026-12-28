using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Ledger.Infrastructure;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Wolverine;

namespace ErpCore.IntegrationTests.Ledger;

/// <summary>
/// The day totals always equal the journal, whatever wrote it. The sums are made here in C#, not with the SQL under test. Every Fact
/// opens its own company.
/// </summary>
public sealed class JournalTotalsTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Day = new(2026, 11, 28);

    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "ledger-totals");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task Every_way_into_the_journal_is_in_the_totals()
    {
        // A receipt through the stock module, then sales with and without goods, one of them dated before the others.
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, product, 5m, 10.00m));
        await AssertTotalsAsync(entries: 1);

        var goods = Invoice(Day, 100.00m, cost: 40.00m);
        await HandleAsync(goods);
        await HandleAsync(Invoice(Day, 200.00m, cost: 0m));
        await HandleAsync(Invoice(Day.AddMonths(-2), 300.00m, cost: 50.00m));
        await AssertTotalsAsync(entries: 4);
        Assert.Equal(
            [(Day.AddMonths(-2), true, 1L), (Day, false, 1L), (Day, true, 1L)],
            (await SourceDaysAsync("sales.invoice")).Select(day => (day.Date, day.HasStockLine, day.Entries)));

        // The same message again, and one that is refused: neither leaves anything.
        await HandleAsync(goods);
        var payment = new PaymentRecorded(
            Guid.CreateVersion7(), _sales.Tenant, Guid.CreateVersion7(), Day, "bank", new Money(50.00m, new Currency("PLN")), null);
        var undo = new PaymentReversed(
            Guid.CreateVersion7(), _sales.Tenant, payment.PaymentId, payment.InvoiceId, Day.AddDays(2), "bank", payment.Amount, null);
        await HandleAsync(undo);
        await AssertTotalsAsync(entries: 4);

        // By hand: an undo, and the undo of that undo.
        var undone = await ReverseByHandAsync(await EntryIdAsync("sales.invoice", goods.InvoiceId));
        await ReverseByHandAsync(undone);
        await AssertTotalsAsync(entries: 6);

        // A payment taken back.
        await HandleAsync(payment);
        await HandleAsync(undo);
        await AssertTotalsAsync(entries: 8);
    }

    [Fact]
    public async Task A_payment_already_reversed_by_hand_is_taken_back_with_two_entries_and_both_are_in_the_totals()
    {
        var payment = new PaymentRecorded(
            Guid.CreateVersion7(), _sales.Tenant, Guid.CreateVersion7(), Day, "bank", new Money(50.00m, new Currency("PLN")), null);
        await HandleAsync(payment);

        // Older versions let a payment's entry be reversed by hand; written as such a version did, then put into the totals.
        await InCompanyAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(Ct);
            await db.LockChartAsync(_sales.Tenant, Ct);
            var original = await db.JournalEntries.SingleAsync(Ct);
            var lines = await db.JournalLines.OrderBy(line => line.LineNo).ToListAsync(Ct);
            await new JournalWriter(db).WriteAsync(
                [new JournalPart(original.Reverse(Day.AddDays(1), DateTimeOffset.UtcNow), [.. lines.Select(line => line.ToLine().Mirror())])], Ct);
            await transaction.CommitAsync(Ct);
            return true;
        });

        await HandleAsync(new PaymentReversed(
            Guid.CreateVersion7(), _sales.Tenant, payment.PaymentId, payment.InvoiceId, Day.AddDays(2), "bank", payment.Amount, null));

        await AssertTotalsAsync(entries: 4);
    }

    [Fact]
    public async Task Twenty_postings_and_undos_at_once_are_all_in_the_totals()
    {
        var first = Enumerable.Range(0, 10).Select(index => Invoice(Day.AddDays(index % 3), 10.00m + index, cost: index % 2)).ToList();
        foreach (var invoice in first)
        {
            await HandleAsync(invoice);
        }

        var ids = await Task.WhenAll(first.Select(invoice => EntryIdAsync("sales.invoice", invoice.InvoiceId)));
        var second = Enumerable.Range(0, 10).Select(index => Invoice(Day.AddDays(2 - (index % 3)), 20.00m + index, cost: index % 2));
        await Task.WhenAll([
            .. second.Select(invoice => Task.Run(() => HandleAsync(invoice), Ct)),
            .. ids.Select(id => Task.Run(() => ReverseByHandAsync(id), Ct))]);

        await AssertTotalsAsync(entries: 30);
    }

    [Fact]
    public async Task A_payment_taken_back_waits_for_the_companys_chart_lock()
    {
        var payment = new PaymentRecorded(
            Guid.CreateVersion7(), _sales.Tenant, Guid.CreateVersion7(), Day, "bank", new Money(50.00m, new Currency("PLN")), null);
        await HandleAsync(payment);

        // The race throws when the undo ends without waiting: two undos would then lock the shared day rows in any order.
        await TableLockRace.RunBehindAsync(
            postgres.MigrationsConnectionString,
            $"SELECT pg_advisory_xact_lock(hashtext('{_sales.Tenant.Value}'))",
            Ct,
            async () =>
            {
                await HandleAsync(new PaymentReversed(
                    Guid.CreateVersion7(), _sales.Tenant, payment.PaymentId, payment.InvoiceId, Day.AddDays(2), "bank", payment.Amount, null));
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            });

        await AssertTotalsAsync(entries: 2);
    }

    [Fact]
    public async Task The_writer_refuses_to_write_outside_a_transaction() =>
        await InCompanyAsync(async db =>
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => new JournalWriter(db).WriteAsync([], Ct));
            return true;
        });

    [Fact]
    public async Task Another_company_sees_no_totals_and_nobody_deletes_them()
    {
        await HandleAsync(Invoice(Day, 100.00m, cost: 40.00m));

        await using var other = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, new TenantId(Guid.CreateVersion7()), Ct);
        Assert.Equal(0, await TestDatabase.CountAsync(other, "SELECT count(*) FROM ledger.account_days", Ct));
        Assert.Equal(0, await TestDatabase.CountAsync(other, "SELECT count(*) FROM ledger.source_days", Ct));

        await using var own = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _sales.Tenant, Ct);
        Assert.True(await TestDatabase.CountAsync(own, "SELECT count(*) FROM ledger.account_days", Ct) > 0);
        foreach (var table in new[] { "account_days", "source_days" })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(own, $"DELETE FROM ledger.{table}", Ct));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        }
    }

    [Theory]
    [InlineData("UPDATE ledger.account_days SET debit = debit + 0.01 WHERE tenant_id = @tenant AND debit > 0")]
    [InlineData("UPDATE ledger.account_days SET credit = credit + 0.01 WHERE tenant_id = @tenant AND credit > 0")]
    [InlineData("UPDATE ledger.account_days SET lines = lines + 1 WHERE tenant_id = @tenant")]
    [InlineData("DELETE FROM ledger.account_days WHERE tenant_id = @tenant")]
    [InlineData("INSERT INTO ledger.account_days (tenant_id, date, account_code, debit, credit, lines) VALUES (@tenant, '2026-01-01', '999', 0, 0, 0)")]
    [InlineData("UPDATE ledger.source_days SET entries = entries + 1 WHERE tenant_id = @tenant")]
    [InlineData("UPDATE ledger.source_days SET fingerprint = fingerprint + 1 WHERE tenant_id = @tenant")]
    [InlineData("DELETE FROM ledger.source_days WHERE tenant_id = @tenant")]
    public async Task A_difference_is_said_in_health_and_the_rebuild_repairs_it(string fault)
    {
        await HandleAsync(Invoice(Day, 100.00m, cost: 40.00m));
        await HandleAsync(Invoice(Day, 70.00m, cost: 0m));
        Assert.Equal(("Healthy", 0), await CheckAsync());

        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        await using (var command = new NpgsqlCommand(fault, owner))
        {
            command.Parameters.AddWithValue("tenant", _sales.Tenant.Value);
            Assert.True(await command.ExecuteNonQueryAsync(Ct) > 0);
        }

        Assert.Equal(("Degraded", 1), await CheckAsync());

        var rebuild = _sales.Handler.Factory.Services.GetServices<IOwnerCommand>().Single(command => command.Argument == "--rebuild-ledger-totals");
        await rebuild.RunAsync(postgres.MigrationsConnectionString, Ct);

        Assert.Equal(("Healthy", 0), await CheckAsync());
        await AssertTotalsAsync(entries: 2);
    }

    [Fact]
    public async Task A_stock_role_mapped_to_another_account_later_is_no_difference()
    {
        await HandleAsync(Invoice(Day, 100.00m, cost: 40.00m));
        var account = await _sales.PostJsonAsync("/api/ledger/accounts", new { code = "998", name = "New stock", type = "asset" });
        Assert.True(account.IsSuccessStatusCode, await account.Content.ReadAsStringAsync(Ct));
        var mapped = await _sales.PutJsonAsync("/api/ledger/roles/inventory", new { accountCode = "998" });
        Assert.True(mapped.IsSuccessStatusCode, await mapped.Content.ReadAsStringAsync(Ct));

        Assert.Equal(("Healthy", 0), await CheckAsync());
    }

    private SalesInvoicePosted Invoice(DateOnly date, decimal net, decimal cost)
    {
        var currency = new Currency("PLN");
        var id = Guid.CreateVersion7();
        return new SalesInvoicePosted(
            id,
            _sales.Tenant,
            $"FV/{id:N}"[..20],
            date,
            Guid.CreateVersion7(),
            new Money(net, currency),
            Money.Zero(currency),
            new Money(net, currency),
            [new SalesPostingLine("goods", "0", new Money(net, currency), Money.Zero(currency))],
            new Money(cost, currency),
            null);
    }

    private async Task HandleAsync(object message)
    {
        await using var scope = _sales.Handler.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(message, Ct);
    }

    private async Task<Guid> ReverseByHandAsync(Guid entry)
    {
        var response = await _sales.PostJsonAsync($"/api/ledger/entries/{entry}/reverse", new { date = Day.AddDays(3) });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private Task<Guid> EntryIdAsync(string sourceType, Guid sourceId) =>
        InCompanyAsync(async db => (await db.JournalEntries.SingleAsync(
            entry => entry.SourceType == sourceType && entry.SourceEventId == sourceId, Ct)).Id.Value);

    private Task<List<SourceDay>> SourceDaysAsync(string sourceType) =>
        InCompanyAsync(db => db.SourceDays.AsNoTracking()
            .Where(day => day.SourceType == sourceType).OrderBy(day => day.Date).ThenBy(day => day.HasStockLine).ToListAsync(Ct));

    /// <summary>Compares now, as the nightly run does, and reads the answer from <c>/health</c>.</summary>
    private async Task<(string? Status, int Count)> CheckAsync()
    {
        Assert.True(await _sales.Handler.Factory.Services.GetRequiredService<JournalTotalsCheck>().RunAsync(Ct));
        var health = await _sales.Client.GetFromJsonAsync<JsonElement>("/health", Ct);
        var check = health.GetProperty("checks").EnumerateArray().Single(entry => entry.GetProperty("name").GetString() == "ledger_totals");
        return (check.GetProperty("status").GetString(), check.GetProperty("data").GetProperty("count").GetInt32());
    }

    private Task<bool> AssertTotalsAsync(int entries) =>
        InCompanyAsync(async db =>
        {
            var journal = await db.JournalEntries.AsNoTracking().ToListAsync(Ct);
            var lines = await db.JournalLines.AsNoTracking().ToListAsync(Ct);
            var stock = await db.AccountRoles.AsNoTracking().Where(role => role.Role == "inventory").Select(role => role.AccountCode).ToListAsync(Ct);
            Assert.Equal(entries, journal.Count);

            Assert.Equal(
                lines.GroupBy(line => (journal.Single(entry => entry.Id == line.EntryId).Date, line.AccountCode))
                    .Select(day => (day.Key.Date, day.Key.AccountCode, day.Sum(line => line.Debit), day.Sum(line => line.Credit), day.LongCount()))
                    .Order(),
                (await db.AccountDays.AsNoTracking().ToListAsync(Ct))
                    .Select(day => (day.Date, day.AccountCode, day.Debit, day.Credit, day.Lines))
                    .Order());
            Assert.Equal(
                journal.GroupBy(entry => (
                        entry.Date, entry.SourceType, Stock: lines.Any(line => line.EntryId == entry.Id && stock.Contains(line.AccountCode))))
                    .Select(day => (day.Key.Date, day.Key.SourceType, day.Key.Stock, day.LongCount(), day.Sum(entry => Mark(entry.SourceEventId))))
                    .Order(),
                (await db.SourceDays.AsNoTracking().ToListAsync(Ct))
                    .Select(day => (day.Date, day.SourceType, day.HasStockLine, day.Entries, day.Fingerprint))
                    .Order());
            return true;
        });

    /// <summary>The last 16 hex digits of the id as a signed number.</summary>
    private static decimal Mark(Guid id) => unchecked((long)Convert.ToUInt64(id.ToString("N")[16..], 16));

    private async Task<T> InCompanyAsync<T>(Func<LedgerDbContext, Task<T>> read)
    {
        await using var scope = _sales.Handler.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = _sales.Tenant;
        return await read(scope.ServiceProvider.GetRequiredService<LedgerDbContext>());
    }
}
