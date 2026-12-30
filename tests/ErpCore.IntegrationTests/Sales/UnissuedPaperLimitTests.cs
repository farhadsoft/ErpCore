using System.Net;
using ErpCore.Modules.Sales.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Sales;

/// <summary>
/// ERPCO-913: the draft preview and the simple form are drawn on every request, so they are limited per company and drawn one at a
/// time; the issued document never waits for either limit. Each test has a host of its own, with low limits.
/// </summary>
public sealed class UnissuedPaperLimitTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    private const string IssueDate = "2026-11-28";

    private SalesHarness _sales = null!;

    private Guid _draft;

    private Guid _posted;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(
            postgres,
            "paper-limit",
            new Dictionary<string, string?> { ["Sales__Print__PerCompanyPerMinute"] = "2", ["Sales__Print__WaitSeconds"] = "1" },
            country: "AZ",
            currency: "AZN",
            taxId: "2222222222");
        await _sales.InitializeAsync();
        var status = await _sales.PostJsonAsync("/api/sales/vat-statuses", new { effectiveFrom = "2026-01-01", isVatPayer = false });
        Assert.True(status.StatusCode == HttpStatusCode.Created, await status.Content.ReadAsStringAsync(Ct));
        var warehouse = await _sales.CreateWarehouseAsync("MAIN");
        var customer = await _sales.CreateCustomerAsync(taxId: "1111111111");
        var product = await _sales.CreateProductAsync("P-1", vatRate: "18");
        await _sales.ReceiveAsync(warehouse, product, 5m, 10.00m);
        _posted = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m, IssueDate);
        await _sales.PostAndReadAsync(_posted);
        _draft = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m, IssueDate);
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task Previews_and_simple_forms_share_one_limit_a_minute_and_the_issued_document_has_none()
    {
        // Refused by a check before the drawing, so none of them counts.
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.Conflict, (await GetAsync($"{_posted}/pdf-preview")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, (await GetAsync($"{_draft}/pdf-preview")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync($"{_posted}/pdf?form=simple")).StatusCode);

        foreach (var path in new[] { $"{_draft}/pdf-preview", $"{_draft}/pdf-preview?form=simple", $"{_posted}/pdf?form=simple" })
        {
            await RefusedAsync("sales.print_rate_limited", await GetAsync(path));
        }

        Assert.Equal(HttpStatusCode.OK, (await GetAsync($"{_posted}/pdf")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync($"{_posted}/pdf")).StatusCode);
    }

    [Fact]
    public async Task While_one_is_drawn_the_next_is_refused_after_its_wait_and_the_issued_document_does_not_wait()
    {
        var gate = _sales.Handler.Factory.Services.GetRequiredService<UnissuedPaperGate>();
        var held = await gate.EnterAsync(TenantId.New(), Ct);
        using (held.Value)
        {
            await RefusedAsync("sales.print_busy", await GetAsync($"{_draft}/pdf-preview"));
            await RefusedAsync("sales.print_busy", await GetAsync($"{_posted}/pdf?form=simple"));
            Assert.Equal(HttpStatusCode.OK, (await GetAsync($"{_posted}/pdf")).StatusCode);
        }
    }

    [Fact]
    public async Task A_drawn_paper_gives_its_turn_back()
    {
        Assert.Equal(HttpStatusCode.OK, (await GetAsync($"{_draft}/pdf-preview")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync($"{_posted}/pdf?form=simple")).StatusCode);

        var gate = _sales.Handler.Factory.Services.GetRequiredService<UnissuedPaperGate>();
        var next = gate.EnterAsync(TenantId.New(), Ct);

        Assert.True(next.IsCompleted);
        (await next).Value.Dispose();
    }

    private Task<HttpResponseMessage> GetAsync(string path) => _sales.Client.GetAsync($"/api/sales/invoices/{path}", Ct);

    private static async Task RefusedAsync(string code, HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal(code, await SalesHarness.CodeOf(response));
        Assert.InRange(response.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 60);
    }
}
