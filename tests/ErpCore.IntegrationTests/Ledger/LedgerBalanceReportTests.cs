using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using Npgsql;

namespace ErpCore.IntegrationTests.Ledger;

/// <summary>
/// The trial balance and the account card over a period (GH #275). The journal rows are written by the table owner so that each test
/// chooses the dates; the reports are read through the API as a member of the company.
/// </summary>
public sealed class LedgerBalanceReportTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private const string November = "from=2026-11-01&to=2026-11-30";

    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "ledger-report");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task The_trial_balance_splits_the_journal_into_opening_turnover_and_closing()
    {
        await EntryAsync("2026-10-31", ("100", 500m, 0m), ("900", 0m, 500m));
        await EntryAsync("2026-11-01", ("100", 10m, 0m), ("700", 0m, 10m));
        await EntryAsync("2026-11-15", ("100", 0m, 40m), ("700", 40m, 0m));
        await EntryAsync("2026-11-30", ("100", 3m, 0m), ("700", 0m, 3m));
        await EntryAsync("2026-12-01", ("100", 1000m, 0m), ("700", 0m, 1000m));
        // Came and went before the period: no balance and no movement, so no row.
        await EntryAsync("2026-09-01", ("555", 7m, 0m), ("555", 0m, 7m));
        // Another company's lines, on the same accounts.
        await EntryAsync(Guid.CreateVersion7(), "2026-11-10", ("100", 9999m, 0m), ("700", 0m, 9999m));

        var report = await GetAsync($"/api/ledger/trial-balance?{November}");

        var rows = report.GetProperty("rows").EnumerateArray().ToDictionary(row => row.GetProperty("code").GetString()!);
        Assert.Equal(["100", "700", "900"], rows.Keys);
        AssertRow(rows["100"], opening: 500m, debit: 13m, credit: 40m, closing: 473m);
        AssertRow(rows["700"], opening: 0m, debit: 40m, credit: 13m, closing: 27m);
        // Only an opening balance: still listed.
        AssertRow(rows["900"], opening: -500m, debit: 0m, credit: 0m, closing: -500m);

        Assert.Equal(500m, Amount(report, "totalOpeningDebit"));
        Assert.Equal(500m, Amount(report, "totalOpeningCredit"));
        Assert.Equal(53m, Amount(report, "totalDebit"));
        Assert.Equal(53m, Amount(report, "totalCredit"));
        Assert.Equal(500m, Amount(report, "totalClosingDebit"));
        Assert.Equal(500m, Amount(report, "totalClosingCredit"));
    }

    [Fact]
    public async Task With_no_start_date_the_opening_balance_is_zero()
    {
        await EntryAsync("2026-10-31", ("100", 500m, 0m), ("900", 0m, 500m));

        var report = await GetAsync("/api/ledger/trial-balance?to=2026-11-30");

        var cash = report.GetProperty("rows").EnumerateArray().Single(row => row.GetProperty("code").GetString() == "100");
        AssertRow(cash, opening: 0m, debit: 500m, credit: 0m, closing: 500m);
    }

    [Fact]
    public async Task The_account_card_pages_past_500_lines_and_carries_the_balance_on()
    {
        // Account 200 is in every company's chart; the card refuses an unknown one.
        await ChartAsync();
        await EntryAsync("2026-10-31", ("200", 1000m, 0m), ("900", 0m, 1000m));
        await ManyAsync("2026-11-02", "200", 501);
        await EntryAsync("2026-11-30", ("200", 0m, 2m), ("200", 5m, 0m), ("900", 0m, 3m));
        await EntryAsync("2026-12-01", ("200", 77m, 0m), ("900", 0m, 77m));

        var first = await GetAsync($"/api/ledger/accounts/200/entries?{November}&limit=500");
        var second = await GetAsync($"/api/ledger/accounts/200/entries?{November}&offset=500&limit=500");

        foreach (var page in new[] { first, second })
        {
            Assert.Equal(503, page.GetProperty("lineCount").GetInt32());
            Assert.Equal(1000m, Amount(page, "openingBalance"));
            Assert.Equal(506m, Amount(page, "totalDebit"));
            Assert.Equal(2m, Amount(page, "totalCredit"));
            Assert.Equal(1504m, Amount(page, "balance"));
        }

        Assert.Equal(500, first.GetProperty("rows").GetArrayLength());
        Assert.Equal(1500m, Amount(first.GetProperty("rows").EnumerateArray().Last(), "balance"));
        // The 501st line, then the two lines one entry puts on the account, in line order.
        Assert.Equal(
            [1501m, 1499m, 1504m],
            second.GetProperty("rows").EnumerateArray().Select(row => Amount(row, "balance")));
    }

    [Fact]
    public async Task The_account_card_leaves_out_another_companys_lines_and_counts_the_open_posting_failures()
    {
        await ChartAsync();
        await EntryAsync("2026-10-31", ("200", 100m, 0m), ("900", 0m, 100m));
        await EntryAsync("2026-11-10", ("200", 20m, 0m), ("900", 0m, 20m));
        var other = Guid.CreateVersion7();
        await EntryAsync(other, "2026-10-15", ("200", 9999m, 0m), ("900", 0m, 9999m));
        await EntryAsync(other, "2026-11-10", ("200", 0m, 8888m), ("900", 8888m, 0m));
        await FailureAsync(_sales.Tenant.Value, resolved: false);
        await FailureAsync(_sales.Tenant.Value, resolved: true);
        await FailureAsync(other, resolved: false);

        var card = await GetAsync($"/api/ledger/accounts/200/entries?{November}");

        Assert.Equal(1, card.GetProperty("lineCount").GetInt32());
        Assert.Equal(100m, Amount(card, "openingBalance"));
        Assert.Equal(20m, Amount(card, "totalDebit"));
        Assert.Equal(0m, Amount(card, "totalCredit"));
        Assert.Equal(120m, Amount(card, "balance"));
        Assert.Equal(1, card.GetProperty("unresolvedPostingFailures").GetInt32());
    }

    [Fact]
    public async Task A_negative_offset_is_refused()
    {
        await ChartAsync();

        var response = await _sales.Client.GetAsync("/api/ledger/accounts/200/entries?offset=-1", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("ledger.request_invalid", await SalesHarness.CodeOf(response));
    }

    private async Task ChartAsync()
    {
        var response = await _sales.PostJsonAsync(
            "/api/ledger/accounts",
            new { code = "200", name = "Receivables", type = "asset" });
        Assert.True(
            response.StatusCode is HttpStatusCode.Created or HttpStatusCode.Conflict,
            await response.Content.ReadAsStringAsync(Ct));
    }

    private async Task<JsonElement> GetAsync(string path)
    {
        var response = await _sales.Client.GetAsync(path, Ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static decimal Amount(JsonElement element, string property) => SalesHarness.Amount(element.GetProperty(property));

    private static void AssertRow(JsonElement row, decimal opening, decimal debit, decimal credit, decimal closing)
    {
        Assert.Equal(opening, Amount(row, "openingBalance"));
        Assert.Equal(debit, Amount(row, "debit"));
        Assert.Equal(credit, Amount(row, "credit"));
        Assert.Equal(closing, Amount(row, "closingBalance"));
    }

    private Task EntryAsync(string date, params (string Account, decimal Debit, decimal Credit)[] lines) =>
        EntryAsync(_sales.Tenant.Value, date, lines);

    private async Task EntryAsync(Guid tenant, string date, params (string Account, decimal Debit, decimal Credit)[] lines)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var entry = Guid.CreateVersion7();
        await InsertEntryAsync(owner, tenant, entry, date);
        for (var index = 0; index < lines.Length; index++)
        {
            await using var command = new NpgsqlCommand(
                "INSERT INTO ledger.journal_lines (id, tenant_id, entry_id, line_no, account_code, debit, credit, currency) "
                + "VALUES (@id, @tenant, @entry, @no, @account, @debit, @credit, 'PLN')",
                owner);
            command.Parameters.AddWithValue("id", Guid.CreateVersion7());
            command.Parameters.AddWithValue("tenant", tenant);
            command.Parameters.AddWithValue("entry", entry);
            command.Parameters.AddWithValue("no", index + 1);
            command.Parameters.AddWithValue("account", lines[index].Account);
            command.Parameters.AddWithValue("debit", lines[index].Debit);
            command.Parameters.AddWithValue("credit", lines[index].Credit);
            await command.ExecuteNonQueryAsync(Ct);
        }
    }

    private async Task FailureAsync(Guid tenant, bool resolved)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var command = new NpgsqlCommand(
            "INSERT INTO ledger.posting_failures (id, tenant_id, source_type, source_event_id, payload, error_code, error_message, occurred_at, resolved_at) "
            + "VALUES (@id, @tenant, 'test.entry', @id, '{}', 'test.failed', 'test', now(), CASE WHEN @resolved THEN now() END)",
            owner);
        command.Parameters.AddWithValue("id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("tenant", tenant);
        command.Parameters.AddWithValue("resolved", resolved);
        await command.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>One entry with <paramref name="count"/> lines of 1.00 debit on one account.</summary>
    private async Task ManyAsync(string date, string account, int count)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var entry = Guid.CreateVersion7();
        await InsertEntryAsync(owner, _sales.Tenant.Value, entry, date);
        await using var command = new NpgsqlCommand(
            "INSERT INTO ledger.journal_lines (id, tenant_id, entry_id, line_no, account_code, debit, credit, currency) "
            + "SELECT gen_random_uuid(), @tenant, @entry, n, @account, 1, 0, 'PLN' FROM generate_series(1, @count) AS n",
            owner);
        command.Parameters.AddWithValue("tenant", _sales.Tenant.Value);
        command.Parameters.AddWithValue("entry", entry);
        command.Parameters.AddWithValue("account", account);
        command.Parameters.AddWithValue("count", count);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task InsertEntryAsync(NpgsqlConnection owner, Guid tenant, Guid entry, string date)
    {
        await using var command = new NpgsqlCommand(
            "INSERT INTO ledger.journal_entries (id, tenant_id, date, description, source_type, source_event_id, posted_at) "
            + "VALUES (@id, @tenant, @date, 'test entry', 'test.entry', @id, now())",
            owner);
        command.Parameters.AddWithValue("id", entry);
        command.Parameters.AddWithValue("tenant", tenant);
        command.Parameters.AddWithValue("date", DateOnly.ParseExact(date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        await command.ExecuteNonQueryAsync(Ct);
    }
}
