using System.Net.Http.Json;
using ErpCore.Modules.Sales.Contracts;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Wolverine;
using Wolverine.Tracking;

namespace ErpCore.IntegrationTests.Ledger;

/// <summary>
/// The ledger posting the approved flow expects: a posted invoice becomes one balanced entry (receivable, revenue, output VAT and the
/// cost of the goods out of stock), a warehouse receipt becomes inventory against goods-received-not-invoiced, and the trial balance
/// adds up to what the journal says. The journal rows are read as the table owner, so the assertion is about what was written, not
/// about what a query happens to return.
///
/// The host is shared by the class, but every Fact opens its own company: a Fact reads the company-wide trial balance, so a
/// company shared with another Fact's invoices would make the assertion depend on the run order.
/// </summary>
public sealed class LedgerPostingTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private SalesHarness _sales = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _sales = SalesHarness.OnHost(await host.EnsureStartedAsync(postgres), "ledger-post");
        await _sales.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _sales.DisposeAsync();

    [Theory]
    [InlineData("/api/ledger/trial-balance?from=abc")]
    [InlineData("/api/ledger/accounts/200/entries?from=abc&to=2026-12-31")]
    [InlineData("/api/ledger/accounts/200/entries?from=2026-01-01&to=abc")]
    public async Task A_ledger_report_asked_for_with_a_date_that_is_not_one_is_refused(string path)
    {
        var response = await _sales.Client.GetAsync(path, Ct);

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("ledger.request_invalid", await SalesHarness.CodeOf(response));
    }

    [Theory]
    [InlineData("card")]
    [InlineData("rename")]
    [InlineData("map")]
    public async Task An_account_that_is_not_in_the_chart_is_named_in_the_answer(string asked)
    {
        using var response = asked switch
        {
            "card" => await _sales.Client.GetAsync("/api/ledger/accounts/9A7/entries", Ct),
            "rename" => await _sales.PutJsonAsync("/api/ledger/accounts/9A7", new { name = "Renamed", isActive = true }),
            _ => await _sales.PutJsonAsync("/api/ledger/roles/vat_output", new { accountCode = "9A7" }),
        };

        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
        using var body = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("ledger.account_unknown", body.RootElement.GetProperty("code").GetString());
        Assert.Equal("9A7", body.RootElement.GetProperty("account").GetString());
    }

    [Fact]
    public async Task A_posted_invoice_posts_receivable_revenue_vat_and_cost_of_goods()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 10m, 10.00m);

        var invoice = await _sales.DraftAsync(customer, warehouse, product, 3m, 20.00m);
        await _sales.TrackedAsync(async () =>
            Assert.Equal(System.Net.HttpStatusCode.OK, (await _sales.PostAsync(invoice)).StatusCode));

        var entry = await SingleEntryAsync("sales.invoice", invoice);

        // The Polish chart: 200 receivables, 730 goods revenue, 221 output VAT, 731 COGS, 330 goods.
        Assert.Equal(73.80m, AmountOf(entry, "200"));
        Assert.Equal(-60.00m, AmountOf(entry, "730"));
        Assert.Equal(-13.80m, AmountOf(entry, "221"));
        Assert.Equal(30.00m, AmountOf(entry, "731"));
        Assert.Equal(-30.00m, AmountOf(entry, "330"));

        var balanceResponse = await _sales.Client.GetAsync("/api/ledger/trial-balance", Ct);
        Assert.True(balanceResponse.IsSuccessStatusCode, await balanceResponse.Content.ReadAsStringAsync(Ct));
        var balance = await balanceResponse.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(
            SalesHarness.Amount(balance.GetProperty("totalDebit")),
            SalesHarness.Amount(balance.GetProperty("totalCredit")));
        Assert.Equal(73.80m, AccountBalance(balance, "200"));
        // Goods: +100 from the receipt the test posted, -30 for what the invoice issued, so 70.
        Assert.Equal(70.00m, AccountBalance(balance, "330"));
    }

    [Fact]
    public async Task A_price_change_credit_note_posts_receivable_revenue_and_vat_and_no_cost_of_goods()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 10m, 10.00m);

        var invoice = await _sales.DraftAsync(customer, warehouse, product, 3m, 20.00m);
        var line = Guid.Empty;
        await _sales.TrackedAsync(async () =>
            line = (await _sales.PostAndReadAsync(invoice)).GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid());

        var created = await _sales.PostJsonAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = "2026-11-28", kind = "price", lines = new[] { new { invoiceLineId = line, newUnitPrice = "17.50" } } });
        Assert.Equal(System.Net.HttpStatusCode.Created, created.StatusCode);
        var note = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        await _sales.TrackedAsync(async () =>
            Assert.Equal(System.Net.HttpStatusCode.OK, (await _sales.PostAsync(note)).StatusCode));

        var entry = await SingleEntryAsync("sales.credit_note", note);

        // The difference is 7.50 net and 1.72 VAT. No goods moved, so 731 and 330 have no line.
        Assert.Equal(-9.22m, AmountOf(entry, "200"));
        Assert.Equal(7.50m, AmountOf(entry, "730"));
        Assert.Equal(1.72m, AmountOf(entry, "221"));
        Assert.False(entry.ContainsKey("731"));
        Assert.False(entry.ContainsKey("330"));
    }

    [Fact]
    public async Task A_not_subject_invoice_posts_one_balanced_entry_with_no_vat_line()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync(code: "NP-1", vatRate: "np");
        await _sales.ReceiveAsync(warehouse, product, 2m, 10.00m);

        var invoice = await _sales.DraftAsync(customer, warehouse, product, 2m, 20.00m);
        await _sales.TrackedAsync(async () =>
            Assert.Equal(System.Net.HttpStatusCode.OK, (await _sales.PostAsync(invoice)).StatusCode));

        var entry = await SingleEntryAsync("sales.invoice", invoice);

        // A supply outside the scope of VAT: receivable and revenue only, no output-VAT line, and the entry still balances.
        Assert.Equal(40.00m, AmountOf(entry, "200"));
        Assert.Equal(-40.00m, AmountOf(entry, "730"));
        Assert.Equal(0m, AmountOf(entry, "221"));
        Assert.Equal(20.00m, AmountOf(entry, "731"));
        Assert.Equal(-20.00m, AmountOf(entry, "330"));
        Assert.Equal(0m, entry.Values.Sum());

        // The column is what the e-qaimə panel will read: the line must say NotSubject, not sit on the default.
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var stored = new NpgsqlCommand(
            "SELECT vat_category FROM sales.invoice_lines WHERE invoice_id = @invoice", owner);
        stored.Parameters.AddWithValue("invoice", invoice);
        Assert.Equal("NotSubject", await stored.ExecuteScalarAsync(Ct));
    }

    [Fact]
    public async Task A_warehouse_receipt_posts_inventory_against_goods_received_not_invoiced()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var product = await _sales.CreateProductAsync();

        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, product, 10m, 10.00m));
        var entry = await SingleEntryAsync("inventory.movement", sourceEventId: null);

        Assert.Equal(100.00m, AmountOf(entry, "330"));
        Assert.Equal(-100.00m, AmountOf(entry, "300"));
    }

    [Fact]
    public async Task The_same_event_delivered_twice_posts_one_entry()
    {
        await using var scope = _sales.Handler.Factory.Services.CreateAsyncScope();
        var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
        var currency = new Currency("PLN");
        var posted = new SalesInvoicePosted(
            Guid.CreateVersion7(),
            _sales.Tenant,
            "FV/2026/0099",
            new DateOnly(2026, 11, 28),
            Guid.CreateVersion7(),
            new Money(100.00m, currency),
            new Money(23.00m, currency),
            new Money(123.00m, currency),
            [new SalesPostingLine("goods", "23", new Money(100.00m, currency), new Money(23.00m, currency))],
            Money.Zero(currency),
            null);

        // The handler runs inline; the second delivery meets the entry the first one wrote.
        await bus.InvokeAsync(posted, Ct);
        await bus.InvokeAsync(posted, Ct);

        Assert.Single(await ReadEntriesAsync("sales.invoice", posted.InvoiceId));
    }

    [Fact]
    public async Task A_refused_posting_is_recorded_and_the_retry_posts_it()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.TrackedAsync(() => _sales.ReceiveAsync(warehouse, product, 10m, 10.00m));

        // The receipt's movement imports the chart first; the remap below must not race that import.
        Assert.Single(await ReadEntriesAsync("inventory.movement", null));

        // An account the chart can point at but that is not active: the posting rule refuses it, the invoice still posts.
        var created = await _sales.PostJsonAsync(
            "/api/ledger/accounts",
            new { code = "999", name = "Inactive VAT", type = "liability", parentCode = (string?)null });
        Assert.Equal(System.Net.HttpStatusCode.Created, created.StatusCode);
        var remapped = await _sales.PutJsonAsync("/api/ledger/roles/vat_output", new { accountCode = "999" });
        Assert.Equal(System.Net.HttpStatusCode.OK, remapped.StatusCode);

        // Deactivate it after the mapping: the role still resolves, the account behind it no longer posts.
        var deactivated = await _sales.PutJsonAsync(
            "/api/ledger/accounts/999",
            new { name = "Inactive VAT", isActive = false });
        Assert.Equal(System.Net.HttpStatusCode.OK, deactivated.StatusCode);

        var invoice = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m);
        await _sales.TrackedAsync(async () =>
            Assert.Equal(System.Net.HttpStatusCode.OK, (await _sales.PostAsync(invoice)).StatusCode));

        var failure = await SingleFailureAsync(invoice);
        Assert.Equal("ledger.account_unknown", failure.GetProperty("errorCode").GetString());
        Assert.Equal("sales.invoice", failure.GetProperty("sourceType").GetString());
        Assert.Empty(await ReadEntriesAsync("sales.invoice", invoice));

        // Fix the role and retry the recorded posting: the entry appears and the failure resolves.
        var fixedRole = await _sales.PutJsonAsync("/api/ledger/roles/vat_output", new { accountCode = "221" });
        Assert.Equal(System.Net.HttpStatusCode.OK, fixedRole.StatusCode);
        var retried = await _sales.PostJsonAsync(
            $"/api/ledger/posting-failures/{failure.GetProperty("id").GetGuid()}/retry",
            new { });
        Assert.True(retried.IsSuccessStatusCode, await retried.Content.ReadAsStringAsync(Ct));

        Assert.Single(await ReadEntriesAsync("sales.invoice", invoice));
        var unresolved = await _sales.Client.GetFromJsonAsync<JsonElement>("/api/ledger/posting-failures?unresolved=true", Ct);
        Assert.Equal(0, unresolved.GetArrayLength());
    }

    /// <summary>The one recorded refusal for an invoice; the tracked session ended once the handler had recorded it.</summary>
    [Fact]
    public async Task An_account_is_created_under_an_existing_parent_only()
    {
        var unknown = await _sales.PostJsonAsync(
            "/api/ledger/accounts",
            new { code = "901", name = "Orphan", type = "expense", parentCode = "900" });
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, unknown.StatusCode);
        var problem = await unknown.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("ledger.account_invalid", problem.GetProperty("code").GetString());
        Assert.True(problem.GetProperty("errors").TryGetProperty("/parentCode", out _));
        var codes = (await _sales.Client.GetFromJsonAsync<JsonElement>("/api/ledger/accounts", Ct))
            .EnumerateArray().Select(account => account.GetProperty("code").GetString()).ToList();
        Assert.DoesNotContain("901", codes);

        var parent = await _sales.PostJsonAsync(
            "/api/ledger/accounts",
            new { code = "900", name = "Parent", type = "expense", parentCode = (string?)null });
        Assert.Equal(System.Net.HttpStatusCode.Created, parent.StatusCode);
        var child = await _sales.PostJsonAsync(
            "/api/ledger/accounts",
            new { code = "901", name = "Child", type = "expense", parentCode = "900" });
        Assert.Equal(System.Net.HttpStatusCode.Created, child.StatusCode);
        Assert.Equal("900", (await child.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("parentCode").GetString());
    }

    private async Task<JsonElement> SingleFailureAsync(Guid invoiceId)
    {
        var failures = await _sales.Client.GetFromJsonAsync<JsonElement>("/api/ledger/posting-failures?unresolved=true", Ct);
        var matching = failures.EnumerateArray()
            .Where(failure => failure.GetProperty("sourceEventId").GetGuid() == invoiceId)
            .ToList();
        if (matching.Count != 1)
        {
            await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
            var dead = await TestDatabase.StringsAsync(
                owner,
                "SELECT exception_type || ': ' || left(exception_message, 300) FROM wolverine.wolverine_dead_letters",
                Ct);
            var stored = await TestDatabase.StringsAsync(
                owner,
                $"SELECT source_type || ' ' || error_code FROM ledger.posting_failures WHERE tenant_id = '{_sales.Tenant.Value}'",
                Ct);
            Assert.Fail($"expected one posting failure for invoice {invoiceId}, got {matching.Count}: [{failures}]; " +
                        $"stored: [{string.Join(" | ", stored)}]; dead letters: [{string.Join(" | ", dead)}]");
        }

        return matching[0];
    }

    [Fact]
    public async Task Two_first_postings_of_a_fresh_company_import_one_chart()
    {
        var warehouse = await _sales.CreateWarehouseAsync();
        var customer = await _sales.CreateCustomerAsync();
        var product = await _sales.CreateProductAsync();
        await _sales.ReceiveAsync(warehouse, product, 10m, 10.00m);

        var first = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m);
        var second = await _sales.DraftAsync(customer, warehouse, product, 1m, 20.00m);

        // Both handlers race the chart import of a company that has none; the advisory lock serialises them.
        HttpResponseMessage[] responses = [];
        await _sales.TrackedAsync(async () => responses = await Task.WhenAll(_sales.PostAsync(first), _sales.PostAsync(second)));
        Assert.All(responses, response => Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode));

        Assert.Single(await ReadEntriesAsync("sales.invoice", first));
        Assert.Single(await ReadEntriesAsync("sales.invoice", second));

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var codes = await TestDatabase.CountAsync(
            owner,
            $"SELECT count(code) FROM ledger.accounts WHERE tenant_id = '{_sales.Tenant.Value}'",
            Ct);
        var distinct = await TestDatabase.CountAsync(
            owner,
            $"SELECT count(DISTINCT code) FROM ledger.accounts WHERE tenant_id = '{_sales.Tenant.Value}'",
            Ct);
        Assert.True(codes > 0, "the chart was not imported at all");
        Assert.Equal(distinct, codes);
    }

    /// <summary>The one entry for a source, with its lines as account → signed amount (debit minus credit).</summary>
    private async Task<Dictionary<string, decimal>> SingleEntryAsync(string sourceType, Guid? sourceEventId)
    {
        var entries = await ReadEntriesAsync(sourceType, sourceEventId);
        if (entries.Count == 0)
        {
            await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
            var failures = await TestDatabase.StringsAsync(
                owner,
                "SELECT source_type || ' ' || error_code || ': ' || error_message FROM ledger.posting_failures",
                Ct);
            Assert.Fail($"no entry for {sourceType}; posting failures: [{string.Join(" | ", failures)}]");
        }

        return Assert.Single(entries);
    }

    private async Task<List<Dictionary<string, decimal>>> ReadEntriesAsync(string sourceType, Guid? sourceEventId)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var sql = sourceEventId is null
            ? "SELECT id FROM ledger.journal_entries WHERE tenant_id = @tenant AND source_type = @type ORDER BY posted_at"
            : "SELECT id FROM ledger.journal_entries WHERE tenant_id = @tenant AND source_type = @type AND source_event_id = @event";
        await using var command = new NpgsqlCommand(sql, owner);
        command.Parameters.AddWithValue("tenant", _sales.Tenant.Value);
        command.Parameters.AddWithValue("type", sourceType);
        if (sourceEventId is { } id)
        {
            command.Parameters.AddWithValue("event", id);
        }

        var ids = new List<Guid>();
        await using (var reader = await command.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                ids.Add(reader.GetGuid(0));
            }
        }

        var entries = new List<Dictionary<string, decimal>>(ids.Count);
        foreach (var entryId in ids)
        {
            await using var lines = new NpgsqlCommand(
                "SELECT account_code, debit, credit FROM ledger.journal_lines WHERE entry_id = @entry ORDER BY line_no",
                owner);
            lines.Parameters.AddWithValue("entry", entryId);
            var perAccount = new Dictionary<string, decimal>(StringComparer.Ordinal);
            await using var reader = await lines.ExecuteReaderAsync(Ct);
            while (await reader.ReadAsync(Ct))
            {
                perAccount[reader.GetString(0)] = reader.GetDecimal(1) - reader.GetDecimal(2);
            }

            entries.Add(perAccount);
        }

        return entries;
    }

    private static decimal AmountOf(Dictionary<string, decimal> entry, string account) =>
        entry.TryGetValue(account, out var amount) ? amount : 0m;

    private static decimal AccountBalance(JsonElement balance, string code) =>
        balance.GetProperty("rows").EnumerateArray()
            .Where(row => row.GetProperty("code").GetString() == code)
            .Select(row => SalesHarness.Amount(row.GetProperty("balance")))
            .Single();
}
