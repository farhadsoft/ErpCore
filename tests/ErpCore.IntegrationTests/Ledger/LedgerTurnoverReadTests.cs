using System.Collections.Concurrent;
using System.Diagnostics;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Payments;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Ledger.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Ledger;

/// <summary>What an account moved, with and without dates (ERPCO-732): without them the lines alone are added up.</summary>
public sealed class LedgerTurnoverReadTests(PostgresFixture postgres, RefundHost host)
    : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await host.EnsureStartedAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Without_dates_every_line_of_the_account_counts_and_the_entries_are_not_read()
    {
        await using var other = await CompanyAsync("turnover-other");
        await other.OpenedAsync("5000.00");

        await using var company = await CompanyAsync("turnover");
        await company.OpenedAsync("100.00");
        await company.OpenedAsync("30.00", "bank");
        await company.SpentAsync(Text(Today.AddDays(-10)), "12.30");

        // Taken back later: both entries count, one on each side.
        var undone = await company.SpentAsync(Text(Today.AddDays(-10)), "5.00");
        await company.TrackedAsync(() => CreatedAsync(company.UndoExpenseAsync(undone, Text(Today))));

        var (all, statement) = await ReadAsync(company, null, null);
        Assert.Equal((105.00m, 17.30m), all);
        Assert.DoesNotContain("journal_entries", statement, StringComparison.Ordinal);

        // The same figure as over a range that holds every entry, which does read them; and each bound alone still cuts.
        var (ranged, dated) = await ReadAsync(company, Today.AddDays(-20), Today);
        Assert.Equal(all, ranged);
        Assert.Contains("journal_entries", dated, StringComparison.Ordinal);
        Assert.Equal((5.00m, 17.30m), (await ReadAsync(company, Today.AddDays(-10), null)).Sums);
        Assert.Equal((100.00m, 17.30m), (await ReadAsync(company, null, Today.AddDays(-10))).Sums);
        Assert.Equal((5000.00m, 0m), (await ReadAsync(other, null, null)).Sums);
    }

    private async Task<SalesHarness> CompanyAsync(string prefix)
    {
        var company = SalesHarness.OnHost(host.Harness, prefix);
        await company.InitializeAsync();
        await company.MapExpensesAsync();
        await company.MapOpeningsAsync();
        await company.StartedAsync(Today.AddDays(-20));
        return company;
    }

    /// <summary>The cash account's two sums, and the statement that read them.</summary>
    private static async Task<((decimal Debit, decimal Credit) Sums, string Statement)> ReadAsync(
        SalesHarness company, DateOnly? from, DateOnly? until)
    {
        await using var scope = company.Handler.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = company.Tenant;
        var ledger = scope.ServiceProvider.GetRequiredService<ILedgerBalanceQuery>();

        using var statements = new Statements();
        var turnover = await ledger.TurnoverAsync("cash", from, until, Ct);
        return ((turnover.Debit, turnover.Credit), Assert.Single(statements.Texts, text => text.Contains("journal_lines", StringComparison.Ordinal)));
    }

    /// <summary>The statements EF sends from this test's own flow; other tests run beside it in the same process.</summary>
    private sealed class Statements : IDisposable, IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>
    {
        private readonly AsyncLocal<bool> _mine = new() { Value = true };

        private readonly ConcurrentBag<IDisposable> _subscriptions = [];

        public Statements() => _subscriptions.Add(DiagnosticListener.AllListeners.Subscribe(this));

        public ConcurrentQueue<string> Texts { get; } = new();

        public void OnNext(DiagnosticListener listener)
        {
            if (listener.Name == DbLoggerCategory.Name)
            {
                _subscriptions.Add(listener.Subscribe(this));
            }
        }

        public void OnNext(KeyValuePair<string, object?> ev)
        {
            if (_mine.Value && ev.Key == RelationalEventId.CommandExecuting.Name && ev.Value is CommandEventData data)
            {
                Texts.Enqueue(data.Command.CommandText);
            }
        }

        public void OnError(Exception error)
        {
        }

        public void OnCompleted()
        {
        }

        public void Dispose()
        {
            foreach (var subscription in _subscriptions)
            {
                subscription.Dispose();
            }
        }
    }
}
