using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.HeavyReads;
using ErpCore.IntegrationTests.Api;
using ErpCore.IntegrationTests.Auth;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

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
    ];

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
            var held = await host.Client.GetAsync("/api/reporting/dashboard", ct);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, held.StatusCode);
            Assert.Equal(HeavyReadMiddleware.Busy, (await held.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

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

            // What a cashier reads beside the till does not wait either: today's expenses, and the old debts of the customer served.
            var expenses = await host.Client.GetAsync("/api/payments/expenses?from=2026-12-27&to=2026-12-27", ct);
            Assert.True(expenses.StatusCode == HttpStatusCode.OK, await expenses.Content.ReadAsStringAsync(ct));
            var owed = await host.Client.GetAsync($"/api/payments/opening-debts?customerId={Guid.NewGuid()}", ct);
            Assert.True(owed.StatusCode == HttpStatusCode.OK, await owed.Content.ReadAsStringAsync(ct));
            var debts = await host.Client.GetAsync("/api/payments/opening-debts", ct);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, debts.StatusCode);
        }

        var free = await host.Client.GetAsync("/api/reporting/dashboard", ct);
        Assert.True(free.StatusCode == HttpStatusCode.OK, await free.Content.ReadAsStringAsync(ct));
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
            .ToList();

        Assert.True(heavy.Count >= 24, $"the scan found only {heavy.Count} heavy routes");
        Assert.All(Lists, list => Assert.Contains(heavy, endpoint => endpoint.Pattern == list));
        Assert.Empty(heavy.Where(endpoint => endpoint.Metadata.GetMetadata<HeavyReadMetadata>() is null).Select(endpoint => endpoint.Pattern));
    }
}
