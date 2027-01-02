using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.HeavyReads;
using ErpCore.IntegrationTests.Api;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Ledger.Infrastructure;
using ErpCore.Modules.Payments.Contracts;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ErpCore.IntegrationTests.HeavyReads;

/// <summary>
/// Rule (ERPCO-738): a route that reads without pages takes its turn. A new export or report without <c>HeavyRead()</c> fails here.
/// </summary>
public sealed class HeavyReadEndpointTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private ApiFactory _factory = null!;

    /// <summary>The reads without pages that are neither an export nor a report.</summary>
    private static readonly string[] Lists =
    [
        "/api/ledger/trial-balance", "/api/catalog/price-setting/file", "/api/payments/payments", "/api/payments/payables",
        "/api/payments/supplier-payments", "/api/payments/supplier-opening-debts", "/api/payments/expenses",
        "/api/payments/transfers", "/api/payments/owner-money", "/api/payments/advances/held", "/api/payments/opening-debts",
        "/api/payments/opening-advances",
        "/api/payments/payments/totals", "/api/payments/supplier-payments/totals",
        "/api/payments/month-end",
    ];

    /// <summary>The home page shares one answer among its readers and works out one at a time (<c>SharedDashboard</c>).</summary>
    private const string HomePage = "/api/reporting/dashboard";

    public ValueTask InitializeAsync()
    {
        _factory = new ApiFactory(postgres, ApiFactory.EmptyPluginsDirectory());
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task The_host_holds_a_report_back_while_another_heavy_read_runs()
    {
        var ct = TestContext.Current.CancellationToken;
        // One second, not none: the host's own background check may hold the turn for a moment when the second request comes.
        await using var host = new BffHarness(postgres, new Dictionary<string, string?> { ["HeavyReads__WaitSeconds"] = "1" });
        await host.InitializeAsync();
        var admin = $"heavy-read-{Guid.NewGuid():N}@example.com";
        await host.SignUpAsync(admin, "Acme");
        await host.ConfirmAsync(admin);
        await host.LoginAsync(admin);

        using (await host.Factory.Services.GetRequiredService<HeavyReadGate>().EnterBackgroundAsync(ct))
        {
            var held = await host.Client.GetAsync("/api/reporting/receivables", ct);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, held.StatusCode);
            Assert.Equal(HeavyReadMiddleware.Busy, (await held.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

            // The home page has a line of its own: nobody opens the program to a refusal because somebody else takes a file.
            var home = await host.Client.GetAsync(HomePage, ct);
            Assert.True(home.StatusCode == HttpStatusCode.OK, await home.Content.ReadAsStringAsync(ct));

            // The trial balance waits only when it has to add up the journal itself: a few rows of day totals do not (ERPCO-729).
            var trial = await host.Client.GetAsync("/api/ledger/trial-balance", ct);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, trial.StatusCode);
            await using (var scope = host.Factory.Services.CreateAsyncScope())
            {
                var totals = scope.ServiceProvider.GetRequiredService<JournalTotalsStatus>();
                foreach (var company in await scope.ServiceProvider.GetRequiredService<ITenantDirectory>().ListAsync(ct))
                {
                    totals.Compared(company, clean: true);
                }
            }

            trial = await host.Client.GetAsync("/api/ledger/trial-balance", ct);
            Assert.True(trial.StatusCode == HttpStatusCode.OK, await trial.Content.ReadAsStringAsync(ct));

            // The till's day total reads one day of the payment list: it does not stand behind a report.
            var day = await host.Client.GetAsync("/api/payments/payments?from=2026-12-27&to=2026-12-27", ct);
            Assert.True(day.StatusCode == HttpStatusCode.OK, await day.Content.ReadAsStringAsync(ct));
            var month = await host.Client.GetAsync("/api/payments/payments?from=2026-12-01&to=2026-12-27", ct);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, month.StatusCode);

            // A page is small whatever the period: the journals go on while a report runs.
            foreach (var path in (string[])["/api/payments/payments?limit=50", "/api/payments/supplier-payments?limit=50"])
            {
                var page = await host.Client.GetAsync(path, ct);
                Assert.True(page.StatusCode == HttpStatusCode.OK, $"{path}: {await page.Content.ReadAsStringAsync(ct)}");
            }

            // A month of expenses, transfers, the owner's money or the totals of a money list is small; a longer period is not.
            foreach (var path in (string[])
            [
                "/api/payments/expenses", "/api/payments/transfers", "/api/payments/owner-money", "/api/payments/payments/totals",
                "/api/payments/supplier-payments/totals",
            ])
            {
                var list = await host.Client.GetAsync($"{path}?from=2026-12-01&to=2026-12-31", ct);
                Assert.True(list.StatusCode == HttpStatusCode.OK, $"{path}: {await list.Content.ReadAsStringAsync(ct)}");
                var year = await host.Client.GetAsync($"{path}?from=2026-01-01&to=2026-12-31", ct);
                Assert.True(year.StatusCode == HttpStatusCode.ServiceUnavailable, $"{path}: a year answered {year.StatusCode}");
            }

            // What a cashier reads beside the till does not wait either: the old debts of the customer served.
            var owed = await host.Client.GetAsync($"/api/payments/opening-debts?customerId={Guid.NewGuid()}", ct);
            Assert.True(owed.StatusCode == HttpStatusCode.OK, await owed.Content.ReadAsStringAsync(ct));
            var debts = await host.Client.GetAsync("/api/payments/opening-debts", ct);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, debts.StatusCode);
        }

        var free = await host.Client.GetAsync("/api/reporting/receivables", ct);
        Assert.True(free.StatusCode == HttpStatusCode.OK, await free.Content.ReadAsStringAsync(ct));
    }

    [Fact]
    public async Task A_home_page_that_does_not_fit_in_memory_is_refused_and_logged()
    {
        var ct = TestContext.Current.CancellationToken;
        var logs = new CapturingLoggerProvider();
        await using var host = new BffHarness(postgres, configureServices: services =>
        {
            services.AddScoped<IMoneyDayQuery, FullMemory>();
            services.AddLogging(logging => logging.AddProvider(logs));
        });
        await host.InitializeAsync();
        var admin = $"home-memory-{Guid.NewGuid():N}@example.com";
        await host.SignUpAsync(admin, "Acme");
        await host.ConfirmAsync(admin);
        await host.LoginAsync(admin);

        var home = await host.Client.GetAsync(HomePage, ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, home.StatusCode);
        Assert.Equal(HeavyReadMiddleware.TooLarge, (await home.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        var line = Assert.Single(logs.Lines, line => line.Category == typeof(HeavyReadMiddleware).FullName);
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Contains(HomePage, line.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_home_page_asked_for_one_date_too_many_is_refused_as_busy()
    {
        var ct = TestContext.Current.CancellationToken;
        var today = new HeldToday();
        await using var host = new BffHarness(postgres, configureServices: services => services.AddScoped<IMoneyDayQuery>(_ => today));
        await host.InitializeAsync();
        var admin = $"home-busy-{Guid.NewGuid():N}@example.com";
        await host.SignUpAsync(admin, "Acme");
        await host.ConfirmAsync(admin);
        await host.LoginAsync(admin);

        // Today's calculation holds the line, so of eight past dates none can be answered: the first answer is the refusal.
        var first = host.Client.GetAsync(HomePage, ct);
        await today.Asked.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
        var past = Enumerable.Range(1, 8).Select(day => host.Client.GetAsync($"{HomePage}?asOf=2026-11-{day:00}", ct)).ToList();
        var refused = await Task.WhenAny(past).WaitAsync(TimeSpan.FromSeconds(30), ct);
        today.GoOn.SetResult();

        var answer = await refused;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, answer.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(10), answer.Headers.RetryAfter?.Delta);
        Assert.Equal(HeavyReadMiddleware.Busy, (await answer.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        past.Remove(refused);
        Assert.All(await Task.WhenAll([first, .. past]), home => Assert.Equal(HttpStatusCode.OK, home.StatusCode));
    }

    [Fact]
    public void Every_export_and_report_takes_its_turn()
    {
        _ = _factory.Services;
        var heavy = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains("GET") == true)
            .Select(endpoint => (Pattern: "/" + endpoint.RoutePattern.RawText?.Trim('/'), endpoint.Metadata))
            .Where(endpoint => endpoint.Pattern.EndsWith("/export", StringComparison.Ordinal)
                || endpoint.Pattern.StartsWith("/api/reporting/", StringComparison.Ordinal)
                || Lists.Contains(endpoint.Pattern, StringComparer.Ordinal))
            // Neither waits here: the home page has its own line, and the start page reads one day only (ERPCO-809).
            .Where(endpoint => endpoint.Pattern is not (HomePage or $"{HomePage}/day"))
            .ToList();

        Assert.True(heavy.Count >= 24, $"the scan found only {heavy.Count} heavy routes");
        Assert.All(Lists, list => Assert.Contains(heavy, endpoint => endpoint.Pattern == list));
        Assert.Empty(heavy.Where(endpoint => endpoint.Metadata.GetMetadata<HeavyReadMetadata>() is null).Select(endpoint => endpoint.Pattern));
    }

    /// <summary>Today's figures wait for the test; a past date does not ask for the money of the day.</summary>
    private sealed class HeldToday : IMoneyDayQuery
    {
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource GoOn { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<IReadOnlyList<ShopMoney>> ReceivedByShopAsync(DateOnly day, CancellationToken cancellationToken)
        {
            Asked.TrySetResult();
            await GoOn.Task.WaitAsync(cancellationToken);
            return [];
        }
    }

    /// <summary>One of the home page's reads runs out of memory.</summary>
    private sealed class FullMemory : IMoneyDayQuery
    {
        public Task<IReadOnlyList<ShopMoney>> ReceivedByShopAsync(DateOnly day, CancellationToken cancellationToken) =>
            throw new InsufficientMemoryException();
    }
}
