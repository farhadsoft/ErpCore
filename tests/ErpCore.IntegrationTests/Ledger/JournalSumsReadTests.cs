using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Ledger.Contracts;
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
/// The reports read the day totals only while the last comparison found them equal to the journal (ERPCO-729): then they show what the
/// journal shows, and in every other case they read the journal. The expected sums are made here in C# from the journal's rows.
/// </summary>
public sealed class JournalSumsReadTests(PostgresFixture postgres, JournalSumsReadTests.Host host)
    : IAsyncLifetime, IClassFixture<JournalSumsReadTests.Host>, IClassFixture<PostgresFixture>
{
    private static readonly DateOnly Day = new(2026, 11, 28);

    private static readonly Currency Pln = new("PLN");

    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private JournalTotalsStatus Status => _sales.Handler.Factory.Services.GetRequiredService<JournalTotalsStatus>();

    public async ValueTask InitializeAsync()
    {
        _sales = SalesHarness.OnHost(await host.StartedAsync(postgres), "ledger-sums");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task Every_report_shows_the_same_figures_from_the_day_totals_as_from_the_journal()
    {
        await using var other = SalesHarness.OnHost(_sales.Handler, "ledger-sums-other");
        await other.InitializeAsync();
        await HandleAsync(Invoice(other.Tenant, Day, 9000.00m, cost: 4000.00m, "goods"));

        // One service on an account of its own, undone the same day: the account ends at zero and is still listed.
        await MapServicesAsync("998");
        var cancelled = Invoice(_sales.Tenant, Day.AddDays(-5), 55.00m, cost: 0m, "service");
        await HandleAsync(cancelled);
        await ReverseByHandAsync(await EntryIdAsync(cancelled.InvoiceId), Day.AddDays(-5));

        // Two accounts under one role: from here on the services are booked apart from the goods.
        await MapServicesAsync("999");

        // Dates go back and forth, so most entries are dated before one already booked.
        var random = new Random(729);
        for (var index = 0; index < 24; index++)
        {
            var date = Day.AddDays(-random.Next(0, 40));
            var kind = index % 3 == 0 ? "service" : "goods";
            var invoice = Invoice(_sales.Tenant, date, random.Next(100, 99_999) / 100m, kind == "goods" ? random.Next(1, 9_999) / 100m : 0m, kind);
            await HandleAsync(invoice);
            var payment = new PaymentRecorded(
                Guid.CreateVersion7(), _sales.Tenant, invoice.InvoiceId, date.AddDays(1), index % 2 == 0 ? "cash" : "bank", invoice.Gross, null);
            await HandleAsync(payment);
            if (index % 5 == 0)
            {
                await HandleAsync(new PaymentReversed(
                    Guid.CreateVersion7(), _sales.Tenant, payment.PaymentId, payment.InvoiceId, date.AddDays(3), payment.Method, payment.Amount, null));
            }

            if (index % 6 == 1)
            {
                // Undone by hand, and every second time the undo is undone too.
                var undone = await ReverseByHandAsync(await EntryIdAsync(invoice.InvoiceId), date.AddDays(2));
                if (index % 12 == 1)
                {
                    await ReverseByHandAsync(undone, date.AddDays(4));
                }
            }
        }

        var journal = await JournalAsync();
        Assert.True(journal.Select(line => line.Account).Distinct().Count() >= 5);
        var first = journal.Min(line => line.Date);
        var last = journal.Max(line => line.Date);
        List<(DateOnly? From, DateOnly? To)> periods =
        [
            (null, null), (first, last), (first, first), (last, last), (first.AddDays(1), null), (null, last.AddDays(-1)),
            (last.AddDays(1), null), (null, first.AddDays(-1)),
            .. Enumerable.Range(0, 8).Select(_ =>
            {
                var from = first.AddDays(random.Next(0, 40));
                return ((DateOnly?)from, (DateOnly?)from.AddDays(random.Next(0, 12)));
            }),
        ];

        foreach (var (from, to) in periods)
        {
            var inPeriod = journal.Where(line => (from is null || line.Date >= from) && (to is null || line.Date <= to)).ToList();
            foreach (var role in (string[])["revenue", "inventory", "receivables", "cash", "bank"])
            {
                var codes = await AccountsAsync(role);
                var expected = (
                    inPeriod.Where(line => codes.Contains(line.Account)).Sum(line => line.Debit),
                    inPeriod.Where(line => codes.Contains(line.Account)).Sum(line => line.Credit));
                Status.Compared(_sales.Tenant, clean: true);
                Assert.Equal(expected, await TurnoverAsync(role, from, to, fromDays: true));
                Status.Compared(_sales.Tenant, clean: false);
                Assert.Equal(expected, await TurnoverAsync(role, from, to, fromDays: false));
            }

            var trial = await SameBothWaysAsync($"/api/ledger/trial-balance?{Query(from, to)}");
            Assert.Equal(inPeriod.Sum(line => line.Debit), SalesHarness.Amount(trial.GetProperty("totalDebit")));
            Assert.Equal(inPeriod.Sum(line => line.Credit), SalesHarness.Amount(trial.GetProperty("totalCredit")));
            var closing = journal.Where(line => to is null || line.Date <= to).ToList();
            var before = journal.Where(line => from is not null && line.Date < from).ToList();
            foreach (var row in trial.GetProperty("rows").EnumerateArray())
            {
                var code = row.GetProperty("code").GetString();
                Assert.Equal(before.Where(line => line.Account == code).Sum(line => line.Debit - line.Credit), SalesHarness.Amount(row.GetProperty("openingBalance")));
                Assert.Equal(closing.Where(line => line.Account == code).Sum(line => line.Debit - line.Credit), SalesHarness.Amount(row.GetProperty("closingBalance")));
            }

            // An account whose lines in the period cancel out is still listed.
            Assert.Equal(
                closing.GroupBy(line => line.Account)
                    .Where(group => group.Any(line => from is null || line.Date >= from) || group.Sum(line => line.Debit - line.Credit) != 0m)
                    .Select(group => group.Key).Order(StringComparer.Ordinal),
                trial.GetProperty("rows").EnumerateArray().Select(row => row.GetProperty("code").GetString()));
        }

        Assert.Contains("998", (await ReadAsync("/api/ledger/trial-balance")).GetProperty("rows").EnumerateArray().Select(row => row.GetProperty("code").GetString()));

        await SameBothWaysAsync($"/api/reporting/sales?from={first:yyyy-MM-dd}&to={last:yyyy-MM-dd}&groupBy=period");
        await SameBothWaysAsync($"/api/reporting/stock?asOf={Day:yyyy-MM-dd}");
        await SameBothWaysAsync($"/api/reporting/receivables?asOf={Day:yyyy-MM-dd}");
        await SameBothWaysAsync("/api/payments/tills");
    }

    [Theory]
    [InlineData("different")]
    [InlineData("not listed")]
    [InlineData("could not be compared")]
    [InlineData("not compared yet")]
    public async Task A_wrong_total_never_reaches_a_report_once_the_comparison_is_not_clean(string state)
    {
        await HandleAsync(Invoice(_sales.Tenant, Day, 100.00m, cost: 40.00m, "goods"));
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        await using (var command = new NpgsqlCommand("UPDATE ledger.account_days SET credit = credit + 7 WHERE tenant_id = @tenant AND credit > 0", owner))
        {
            command.Parameters.AddWithValue("tenant", _sales.Tenant.Value);
            Assert.True(await command.ExecuteNonQueryAsync(Ct) > 0);
        }

        if (state != "not compared yet")
        {
            // Held equal, the reports do read the totals: the wrong one shows, so this test can fail.
            Status.Compared(_sales.Tenant, clean: true);
            Assert.Equal(107.00m, (await TurnoverAsync("revenue", null, null, fromDays: true)).Credit);
            Assert.Equal(107.00m, (await TurnoverAsync("revenue", Day, Day, fromDays: true)).Credit);
            Assert.NotEqual(140.00m, await TrialCreditAsync());
        }

        switch (state)
        {
            case "different":
                Assert.True(await _sales.Handler.Factory.Services.GetRequiredService<JournalTotalsCheck>().RunAsync(Ct));
                break;
            case "not listed":
                Status.Fail();
                break;
            case "could not be compared":
                Status.Compared(_sales.Tenant, clean: false);
                break;
        }

        Assert.Equal(100.00m, (await TurnoverAsync("revenue", null, null, fromDays: false)).Credit);
        Assert.Equal(100.00m, (await TurnoverAsync("revenue", Day, Day, fromDays: false)).Credit);
        Assert.Equal(140.00m, await TrialCreditAsync());
    }

    [Fact]
    public async Task A_clean_comparison_lets_the_reports_read_the_totals_and_only_of_that_company()
    {
        await HandleAsync(Invoice(_sales.Tenant, Day, 100.00m, cost: 40.00m, "goods"));
        Assert.False(Status.IsClean(_sales.Tenant));

        Assert.True(await _sales.Handler.Factory.Services.GetRequiredService<JournalTotalsCheck>().RunAsync(Ct));

        Assert.True(Status.IsClean(_sales.Tenant));
        Assert.False(Status.IsClean(new TenantId(Guid.CreateVersion7())));
        Assert.Equal(100.00m, (await TurnoverAsync("revenue", null, null, fromDays: true)).Credit);
    }

    private static string Query(DateOnly? from, DateOnly? to) =>
        string.Join('&', new[] { from is { } start ? $"from={start:yyyy-MM-dd}" : null, to is { } end ? $"to={end:yyyy-MM-dd}" : null }.OfType<string>());

    private static SalesInvoicePosted Invoice(TenantId tenant, DateOnly date, decimal net, decimal cost, string kind)
    {
        var id = Guid.CreateVersion7();
        return new SalesInvoicePosted(
            id, tenant, $"FV/{id:N}"[..20], date, Guid.CreateVersion7(), new Money(net, Pln), Money.Zero(Pln), new Money(net, Pln),
            [new SalesPostingLine(kind, "0", new Money(net, Pln), Money.Zero(Pln))], new Money(cost, Pln), null);
    }

    private async Task MapServicesAsync(string code)
    {
        var account = await _sales.PostJsonAsync("/api/ledger/accounts", new { code, name = "Services " + code, type = "revenue" });
        Assert.True(account.IsSuccessStatusCode, await account.Content.ReadAsStringAsync(Ct));
        var mapped = await _sales.PutJsonAsync("/api/ledger/roles/revenue_services", new { accountCode = code });
        Assert.True(mapped.IsSuccessStatusCode, await mapped.Content.ReadAsStringAsync(Ct));
    }

    private async Task<JsonElement> SameBothWaysAsync(string path)
    {
        Status.Compared(_sales.Tenant, clean: true);
        var days = await ReadAsync(path);
        Status.Compared(_sales.Tenant, clean: false);
        var journal = await ReadAsync(path);
        Assert.Equal(journal.GetRawText(), days.GetRawText());
        return days;
    }

    private async Task<JsonElement> ReadAsync(string path)
    {
        var response = await _sales.Client.GetAsync(path, Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path}: {await response.Content.ReadAsStringAsync(Ct)}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private async Task<decimal> TrialCreditAsync() =>
        SalesHarness.Amount((await ReadAsync("/api/ledger/trial-balance")).GetProperty("totalCredit"));

    private async Task HandleAsync(object message)
    {
        await using var scope = _sales.Handler.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(message, Ct);
    }

    private async Task<Guid> ReverseByHandAsync(Guid entry, DateOnly date)
    {
        var response = await _sales.PostJsonAsync($"/api/ledger/entries/{entry}/reverse", new { date });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private Task<Guid> EntryIdAsync(Guid sourceId) =>
        InCompanyAsync(async services => (await services.GetRequiredService<LedgerDbContext>().JournalEntries
            .SingleAsync(entry => entry.SourceType == "sales.invoice" && entry.SourceEventId == sourceId, Ct)).Id.Value);

    private Task<List<string>> AccountsAsync(string role) =>
        InCompanyAsync(async services => (await services.GetRequiredService<LedgerDbContext>().AccountRoles.AsNoTracking().ToListAsync(Ct))
            .Where(mapping => mapping.Role == role
                || mapping.Role.StartsWith(role + "_", StringComparison.Ordinal)
                || mapping.Role.StartsWith(role + ".", StringComparison.Ordinal))
            .Select(mapping => mapping.AccountCode).Distinct().ToList());

    private Task<List<(DateOnly Date, string Account, decimal Debit, decimal Credit)>> JournalAsync() =>
        InCompanyAsync(async services =>
        {
            var db = services.GetRequiredService<LedgerDbContext>();
            var dates = await db.JournalEntries.AsNoTracking().ToDictionaryAsync(entry => entry.Id, entry => entry.Date, Ct);
            return (await db.JournalLines.AsNoTracking().ToListAsync(Ct))
                .Select(line => (dates[line.EntryId], line.AccountCode, line.Debit, line.Credit)).ToList();
        });

    private Task<(decimal Debit, decimal Credit)> TurnoverAsync(string role, DateOnly? from, DateOnly? until, bool fromDays) =>
        InCompanyAsync(async services =>
        {
            var turnover = await services.GetRequiredService<ILedgerBalanceQuery>().TurnoverAsync(role, from, until, Ct);
            Assert.Equal(fromDays, services.GetRequiredService<JournalSums>().FromDays);
            return (turnover.Debit, turnover.Credit);
        });

    private async Task<T> InCompanyAsync<T>(Func<IServiceProvider, Task<T>> read)
    {
        await using var scope = _sales.Handler.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = _sales.Tenant;
        return await read(scope.ServiceProvider);
    }

    /// <summary>
    /// One host for the class, without the comparison that runs by itself two minutes after a start: it would change the status a test
    /// has just set. The tests that need a comparison run it themselves.
    /// </summary>
    public sealed class Host : IAsyncDisposable
    {
        private BffHarness? _harness;

        internal async ValueTask<BffHarness> StartedAsync(PostgresFixture postgres)
        {
            if (_harness is null)
            {
                var harness = new BffHarness(postgres, configureServices: services =>
                    services.Remove(services.Single(service => service.ImplementationType == typeof(JournalTotalsCheckService))));
                await harness.InitializeAsync();
                _harness = harness;
            }

            return _harness;
        }

        public async ValueTask DisposeAsync()
        {
            if (_harness is not null)
            {
                await _harness.DisposeAsync();
            }
        }
    }
}
