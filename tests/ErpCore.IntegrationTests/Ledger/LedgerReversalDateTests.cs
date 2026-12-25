using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;

namespace ErpCore.IntegrationTests.Ledger;

/// <summary>
/// The date of a reversal by hand: not before the entry's own, not after the later of that date and the company's today. The company
/// is in Baku and the clock stands on the evening of 31 December UTC, so the company's today is already 1 January.
/// </summary>
public sealed class LedgerReversalDateTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    // A New Year still to come: the sign-in cookie expires by this clock, and the test client reads that expiry by the real one.
    private static readonly int Year = DateTime.UtcNow.Year + 1;

    private static readonly string UtcToday = $"{Year}-12-31";

    private static readonly string CompanyToday = $"{Year + 1}-01-01";

    private BffHarness _harness = null!;

    private SalesHarness _company = null!;

    private Guid _warehouse;

    private Guid _product;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres, now: new DateTimeOffset(Year, 12, 31, 20, 30, 0, TimeSpan.Zero));
        await _harness.InitializeAsync();
        _company = SalesHarness.OnHost(_harness, "reversal-date", "AZ", "AZN");
        await _company.InitializeAsync();
        _warehouse = await _company.CreateWarehouseAsync();
        _product = await _company.CreateProductAsync(vatRate: "18");
    }

    public async ValueTask DisposeAsync()
    {
        await _company.DisposeAsync();
        await _harness.DisposeAsync();
    }

    [Fact]
    public async Task A_reversal_is_dated_from_the_entrys_date_up_to_the_companys_today()
    {
        var first = await ReceiptEntryAsync(UtcToday);
        var second = await ReceiptEntryAsync(UtcToday);

        await AssertRefusedAsync(first, $"{Year}-12-30", HttpStatusCode.Conflict, "ledger.reverse_date_early");
        await AssertRefusedAsync(first, $"{Year + 1}-01-02", HttpStatusCode.BadRequest, "ledger.reverse_date_future");
        Assert.Equal(0, await ReversalsAsync());

        // The company's today, which is tomorrow in UTC; and the entry's own date.
        Assert.Equal(HttpStatusCode.OK, (await ReverseAsync(first, CompanyToday)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ReverseAsync(second, UtcToday)).StatusCode);
        Assert.Equal(2, await ReversalsAsync());
    }

    [Fact]
    public async Task An_entry_dated_after_today_is_reversed_on_its_own_date()
    {
        var entry = await ReceiptEntryAsync(CompanyToday);

        // A move west leaves the entry a day ahead of the company's today.
        var moved = await _company.PutJsonAsync("/api/identity/company/time-zone", new { timeZone = "UTC" });
        Assert.Equal(HttpStatusCode.NoContent, moved.StatusCode);

        await AssertRefusedAsync(entry, $"{Year + 1}-01-02", HttpStatusCode.BadRequest, "ledger.reverse_date_future");
        Assert.Equal(HttpStatusCode.OK, (await ReverseAsync(entry, CompanyToday)).StatusCode);
    }

    [Theory]
    [InlineData("31.12.2030")]
    [InlineData("2030-13-01")]
    [InlineData("")]
    public async Task A_badly_written_date_answers_400(string date)
    {
        var entry = await ReceiptEntryAsync(UtcToday);

        var problem = await AssertRefusedAsync(entry, date, HttpStatusCode.BadRequest, "ledger.request_invalid");

        Assert.True(problem.GetProperty("errors").TryGetProperty("/date", out _), problem.ToString());
        Assert.Equal(0, await ReversalsAsync());
    }

    /// <summary>A receipt dated <paramref name="date"/> and the id of the journal entry it made.</summary>
    private async Task<string> ReceiptEntryAsync(string date)
    {
        var before = await EntriesAsync();
        await _company.TrackedAsync(async () =>
        {
            var created = await _company.PostJsonAsync(
                "/api/inventory/receipts",
                new
                {
                    warehouseId = _warehouse,
                    documentDate = date,
                    lines = new[] { new { productId = _product, quantity = "1", unitCost = "10.00" } },
                });
            Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync(Ct));
        });

        return Assert.Single((await EntriesAsync()).Except(before));
    }

    private Task<HttpResponseMessage> ReverseAsync(string entry, string date) =>
        _company.PostJsonAsync($"/api/ledger/entries/{entry}/reverse", new { date });

    private async Task<JsonElement> AssertRefusedAsync(string entry, string date, HttpStatusCode status, string code)
    {
        var response = await ReverseAsync(entry, date);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode} for '{date}': {body}");
        var problem = JsonSerializer.Deserialize<JsonElement>(body);
        Assert.Equal(code, problem.GetProperty("code").GetString());
        return problem;
    }

    private async Task<IReadOnlyList<string>> EntriesAsync()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.StringsAsync(
            owner,
            string.Create(CultureInfo.InvariantCulture, $"SELECT id::text FROM ledger.journal_entries WHERE tenant_id = '{_company.Tenant.Value}'"),
            Ct);
    }

    private async Task<long> ReversalsAsync()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.CountAsync(
            owner,
            $"SELECT count(*) FROM ledger.journal_entries WHERE tenant_id = '{_company.Tenant.Value}' AND reverses_entry_id IS NOT NULL",
            Ct);
    }
}
