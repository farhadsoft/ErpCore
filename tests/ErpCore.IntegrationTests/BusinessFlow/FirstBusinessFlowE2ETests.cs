using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ErpCore.IntegrationTests.Sales;
using Npgsql;

namespace ErpCore.IntegrationTests.BusinessFlow;

/// <summary>
/// The first business flow end to end, in the order the owner walks it: customer, product, ten units received, three invoiced, the
/// posting that numbers the document and posts it, the payment that settles it, and the credit note that returns one unit. Every
/// number is asserted where the owner reads it: the stock balance, the invoice and credit-note numbers, the trial balance and the two
/// accounts (200 receivables, 330 goods), plus the PDF download. The inventory account is the guard against a credit note that
/// forgets the cost of the goods it takes back.
/// </summary>
public sealed class FirstBusinessFlowE2ETests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = new SalesHarness(postgres, "first-flow");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Fact]
    public async Task A_company_sells_receives_pays_and_corrects_one_unit()
    {
        // 1-2. A customer and a product, through the same metadata the SPA uses.
        var customer = await _sales.CreateCustomerAsync("Acme Sp. z o.o.", "1111111111");
        var product = await _sales.CreateProductAsync(code: "WIDGET", kind: "goods", vatRate: "23");

        // 3. Ten units at 10.00 into the warehouse.
        var warehouse = await _sales.CreateWarehouseAsync();
        await _sales.ReceiveAsync(warehouse, product, 10m, 10.00m);
        Assert.Equal(10m, await _sales.StockAsync(warehouse, product));

        // 4. Three units at 20.00 net, posted on 2026-11-28. The ledger handler runs in this host, so the tracked session is the
        //    completion signal: it ends once the entry exists.
        var invoice = await _sales.DraftAsync(customer, warehouse, product, 3m, 20.00m, issueDate: "2026-11-28");
        JsonElement posted = default;
        await _sales.TrackedAsync(async () => posted = await _sales.PostAndReadAsync(invoice));
        Assert.Equal("FV/2026/0001", posted.GetProperty("number").GetString());
        Assert.Equal(73.80m, SalesHarness.Amount(posted.GetProperty("gross")));
        Assert.Equal(7m, await _sales.StockAsync(warehouse, product));
        var lineId = posted.GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();

        // 5. What the owner reads once the ledger handler has run.
        var afterInvoice = await TrialBalanceAsync();
        Assert.Equal(0, afterInvoice.GetProperty("unresolvedPostingFailures").GetInt32());
        Assert.Equal(
            SalesHarness.Amount(afterInvoice.GetProperty("totalDebit")),
            SalesHarness.Amount(afterInvoice.GetProperty("totalCredit")));
        Assert.Equal(1, await JournalEntriesAsync(invoice));
        AssertBalance(73.80m, afterInvoice, "200");
        AssertBalance(70.00m, afterInvoice, "330");

        var receivable = await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/payments/receivables/{invoice}", Ct);
        Assert.Equal("73.80", receivable.GetProperty("outstanding").GetString());

        var pdf = await _sales.Client.GetAsync($"/api/sales/invoices/{invoice}/pdf", Ct);
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("%PDF", Encoding.ASCII.GetString((await pdf.Content.ReadAsByteArrayAsync(Ct))[..4]));

        // 6. The buyer pays in full: the receivable is settled, cash and receivables carry it.
        HttpResponseMessage? payment = null;
        await _sales.TrackedAsync(async () => payment = await _sales.Handler.PostJsonAsync(
            "/api/payments/payments",
            new { invoiceId = invoice, amount = "73.80", method = "bank", paymentDate = "2026-11-28" }));
        Assert.Equal(HttpStatusCode.Created, payment!.StatusCode);

        var afterPayment = await TrialBalanceAsync();
        AssertBalance(73.80m, afterPayment, "120");
        AssertBalance(0.00m, afterPayment, "200");
        Assert.Equal(
            "0.00",
            (await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/payments/receivables/{invoice}", Ct))
            .GetProperty("outstanding").GetString());

        // 7. One unit comes back: a credit note at the original line's cost. Goods end at eight units (80.00) and the receivable
        //    stays negative until the company refunds or offsets it.
        var creditNote = await _sales.Handler.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = "2026-11-28", lines = new[] { new { invoiceLineId = lineId, quantity = "1" } } });
        Assert.Equal(HttpStatusCode.Created, creditNote.StatusCode);
        var creditId = (await creditNote.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        HttpResponseMessage? postedCredit = null;
        await _sales.TrackedAsync(async () => postedCredit = await _sales.PostAsync(creditId));
        Assert.Equal(HttpStatusCode.OK, postedCredit!.StatusCode);
        Assert.Equal("KOR/2026/0001", (await postedCredit.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("number").GetString());
        Assert.Equal(8m, await _sales.StockAsync(warehouse, product));

        var afterCredit = await TrialBalanceAsync();
        Assert.Equal(0, afterCredit.GetProperty("unresolvedPostingFailures").GetInt32());
        Assert.Equal(
            SalesHarness.Amount(afterCredit.GetProperty("totalDebit")),
            SalesHarness.Amount(afterCredit.GetProperty("totalCredit")));
        Assert.Equal(1, await JournalEntriesAsync(creditId));
        AssertBalance(-24.60m, afterCredit, "200");
        AssertBalance(80.00m, afterCredit, "330");
        Assert.Equal(
            "-24.60",
            (await _sales.Client.GetFromJsonAsync<JsonElement>($"/api/payments/receivables/{invoice}", Ct))
            .GetProperty("outstanding").GetString());
    }

    /// <summary>The trial balance the owner reads; the tracked session before it ended once the handler had posted.</summary>
    private async Task<JsonElement> TrialBalanceAsync() =>
        await _sales.Client.GetFromJsonAsync<JsonElement>("/api/ledger/trial-balance", Ct);

    /// <summary>The trial balance as one line, so a failed assertion names the ledger and not only the expected number.</summary>
    private static string Describe(JsonElement trialBalance) =>
        $"total debit {trialBalance.GetProperty("totalDebit")}, total credit {trialBalance.GetProperty("totalCredit")}, "
        + $"unresolved failures {trialBalance.GetProperty("unresolvedPostingFailures")}, rows: "
        + string.Join(
            ", ",
            trialBalance.GetProperty("rows").EnumerateArray().Select(row =>
                $"{row.GetProperty("code").GetString()}={row.GetProperty("balance").GetString()}"));

    /// <summary>Asserts one account's balance, naming the whole ledger when it differs.</summary>
    private static void AssertBalance(decimal expected, JsonElement trialBalance, string code)
    {
        var actual = AccountBalance(trialBalance, code);
        Assert.True(actual == expected, $"account {code}: expected {expected}, actual {actual}; {Describe(trialBalance)}");
    }

    /// <summary>One account's balance in the trial balance; a chart that does not have the code yet reads zero.</summary>
    private static decimal AccountBalance(JsonElement trialBalance, string code)
    {
        var row = trialBalance.GetProperty("rows").EnumerateArray()
            .SingleOrDefault(candidate => candidate.GetProperty("code").GetString() == code);
        return row.ValueKind == JsonValueKind.Undefined ? 0m : SalesHarness.Amount(row.GetProperty("balance"));
    }

    private async Task<long> JournalEntriesAsync(Guid sourceEventId)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_sales.Handler.OwnerConnectionString, Ct);
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM ledger.journal_entries WHERE tenant_id = @tenant AND source_event_id = @event",
            owner);
        command.Parameters.AddWithValue("tenant", _sales.Tenant.Value);
        command.Parameters.AddWithValue("event", sourceEventId);
        return (long) (await command.ExecuteScalarAsync(Ct))!;
    }
}
