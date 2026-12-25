using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Payments;
using ErpCore.IntegrationTests.Sales;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Ledger;

/// <summary>
/// One call posts every open posting failure of the company again (ERPCO-657): the rows release 0.1.6 stored without a currency too, and
/// an undo recorded before what it takes back. One that fails again, or cannot even be read, is counted and stops nobody else. Who may
/// call it is in the permission matrix.
/// </summary>
public sealed class RetryAllPostingsTests(PostgresFixture postgres, RefundHost host) : IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private const string RetryAll = "/api/ledger/posting-failures/retry";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_open_failure_is_posted_whatever_the_order_and_those_that_fail_again_stop_nobody()
    {
        await host.EnsureStartedAsync(postgres);
        await using var company = await OpenAsync(host, "retry-all");
        await using var other = await OpenAsync(host, "retry-all-other");
        var accounts = await RefuseAsync(company);
        await RefuseAsync(other);
        var refused = await OpenFailuresAsync(company);
        Assert.Contains(refused, row => row.GetProperty("sourceType").GetString() == "payments.payment_reversal");
        Assert.Contains(refused, row => row.GetProperty("sourceType").GetString() == "payments.refund_reversal");

        var tenant = company.Sales.Tenant.Value;
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(company.Sales.Handler.OwnerConnectionString, Ct);

        // As 0.1.6 left them, with the undos recorded before their originals.
        Assert.Equal(
            refused.Count,
            await TestDatabase.ExecuteAsync(
                owner,
                "UPDATE ledger.posting_failures SET " +
                "payload = replace(payload::text, '\"currency\": \"PLN\"', '\"currency\": null')::jsonb, " +
                "occurred_at = CASE WHEN source_type LIKE '%\\_reversal' THEN occurred_at - interval '1 day' ELSE occurred_at END " +
                $"WHERE tenant_id = '{tenant}'",
                Ct));

        // Two more rows, tried before all others: a payload nobody can read, and one the ledger refuses again.
        foreach (var (sourceType, payload) in new[] { ("sales.invoice", "[]"), ("no.such_source", "{}") })
        {
            Assert.Equal(
                1,
                await TestDatabase.ExecuteAsync(
                    owner,
                    "INSERT INTO ledger.posting_failures (id, tenant_id, source_type, source_event_id, payload, error_code, error_message, occurred_at) " +
                    $"VALUES (gen_random_uuid(), '{tenant}', '{sourceType}', gen_random_uuid(), '{payload}', 'test.old', 'Old', now() - interval '9 days')",
                    Ct));
        }

        // A third fails only when it is saved: a payment too large for the journal. Its turn is after the undos, right before a row that
        // can be posted: a refusal in between would clear what the failed save left tracked, and hide that it reaches the next row.
        Assert.Equal(
            1,
            await TestDatabase.ExecuteAsync(
                owner,
                "INSERT INTO ledger.posting_failures (id, tenant_id, source_type, source_event_id, payload, error_code, error_message, occurred_at) " +
                "SELECT gen_random_uuid(), tenant_id, source_type, fresh.id, " +
                "jsonb_set(jsonb_set(payload, '{paymentId}', to_jsonb(fresh.id)), '{amount,amount}', '100000000000000000'), " +
                "'test.old', 'Old', occurred_at - interval '12 hours' " +
                "FROM ledger.posting_failures, (SELECT gen_random_uuid() AS id) AS fresh " +
                $"WHERE tenant_id = '{tenant}' AND source_type = 'payments.payment' LIMIT 1",
                Ct));

        await RestoreAsync(company, accounts);
        var untouched = await RowsOfAsync(owner, other);

        await AssertCountsAsync(company, posted: refused.Count, failed: 3);

        // The refused one says why now; the unreadable one and the one that cannot be saved are as they were.
        var left = await OpenFailuresAsync(company);
        Assert.Equal(
            ["no.such_source ledger.source_unknown", "payments.payment test.old", "sales.invoice test.old"],
            left.Select(row => $"{row.GetProperty("sourceType").GetString()} {row.GetProperty("errorCode").GetString()}").Order(StringComparer.Ordinal));
        foreach (var row in refused)
        {
            Assert.Equal(
                1,
                await TestDatabase.CountAsync(
                    owner,
                    $"SELECT count(*) FROM ledger.journal_entries WHERE tenant_id = '{tenant}' " +
                    $"AND source_type = '{row.GetProperty("sourceType").GetString()}' AND source_event_id = '{row.GetProperty("sourceEventId").GetGuid()}'",
                    Ct));
        }

        Assert.Equal(untouched, await RowsOfAsync(owner, other));

        // The audit names who asked for it, also for the rows posted in a scope of their own.
        var user = await company.ReadAsync("/bff/user");
        Assert.Equal(
            [user.GetProperty("userId").GetString()!],
            await TestDatabase.StringsAsync(
                owner,
                "SELECT DISTINCT coalesce(user_id::text, 'nobody') FROM audit.entries " +
                $"WHERE tenant_id = '{tenant}' AND entity_type = 'PostingFailure' AND action = 'Updated'",
                Ct));

        // Again: nothing is booked twice, the three are tried again.
        var entries = await EntryCountAsync(owner, company);
        await AssertCountsAsync(company, posted: 0, failed: 3);
        Assert.Equal(entries, await EntryCountAsync(owner, company));
    }

    [Fact]
    public async Task With_nothing_open_the_call_answers_zero()
    {
        await host.EnsureStartedAsync(postgres);
        await using var company = await OpenAsync(host, "retry-none");

        await AssertCountsAsync(company, posted: 0, failed: 0);
    }

    /// <summary>
    /// Points the receivables and the stock role at a closed account, so that a sale, a return, a refund, a payment and both undos are
    /// refused. Answers the accounts the two roles had.
    /// </summary>
    private static async Task<Dictionary<string, string>> RefuseAsync(RefundCompany company)
    {
        var sales = company.Sales;
        Assert.Equal(
            HttpStatusCode.Created,
            (await sales.PostJsonAsync("/api/ledger/accounts", new { code = "999", name = "Closed", type = "asset", parentCode = (string?)null })).StatusCode);
        var accounts = (await company.ReadAsync("/api/ledger/roles")).EnumerateArray()
            .Where(role => role.GetProperty("role").GetString() is "receivables" or "inventory")
            .ToDictionary(role => role.GetProperty("role").GetString()!, role => role.GetProperty("accountCode").GetString()!);
        Assert.Equal(2, accounts.Count);
        await RestoreAsync(company, accounts.ToDictionary(entry => entry.Key, _ => "999"));
        Assert.Equal(HttpStatusCode.OK, (await sales.PutJsonAsync("/api/ledger/accounts/999", new { name = "Closed", isActive = false })).StatusCode);

        await sales.TrackedAsync(async () =>
        {
            var returned = await company.OwedInvoiceAsync();
            var refund = (await CreatedAsync(company.RefundAsync(returned, "100.00", "bank", Today.AddDays(-2)))).GetProperty("id").GetGuid();
            await CreatedAsync(company.UndoRefundAsync(refund, Today.AddDays(-1)));
            var paid = await company.PaidAsync(await company.InvoiceAsync(), "100.00", Today.AddDays(-5));
            await CreatedAsync(company.UndoAsync(paid, Today.AddDays(-1)));
        });
        return accounts;
    }

    private static async Task RestoreAsync(RefundCompany company, Dictionary<string, string> accounts)
    {
        foreach (var (role, account) in accounts)
        {
            Assert.Equal(HttpStatusCode.OK, (await company.Sales.PutJsonAsync($"/api/ledger/roles/{role}", new { accountCode = account })).StatusCode);
        }
    }

    private static async Task<List<JsonElement>> OpenFailuresAsync(RefundCompany company) =>
        [.. (await company.ReadAsync("/api/ledger/posting-failures")).EnumerateArray()];

    /// <summary>As the screen calls it: no body, no key.</summary>
    private static async Task AssertCountsAsync(RefundCompany company, int posted, int failed)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, RetryAll);
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(company.Sales.Client));
        var response = await company.Sales.Client.SendAsync(request, Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        var counts = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(
            (posted + failed, posted, failed),
            (counts.GetProperty("total").GetInt32(), counts.GetProperty("posted").GetInt32(), counts.GetProperty("failed").GetInt32()));
    }

    private static Task<List<string>> RowsOfAsync(Npgsql.NpgsqlConnection owner, RefundCompany company) =>
        TestDatabase.StringsAsync(
            owner,
            $"SELECT row_to_json(f)::text FROM ledger.posting_failures f WHERE tenant_id = '{company.Sales.Tenant.Value}' ORDER BY id",
            Ct);

    private static Task<long> EntryCountAsync(Npgsql.NpgsqlConnection owner, RefundCompany company) =>
        TestDatabase.CountAsync(owner, $"SELECT count(*) FROM ledger.journal_entries WHERE tenant_id = '{company.Sales.Tenant.Value}'", Ct);
}
