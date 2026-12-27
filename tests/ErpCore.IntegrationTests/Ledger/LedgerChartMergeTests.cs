using System.Net;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Wolverine;

namespace ErpCore.IntegrationTests.Ledger;

/// <summary>
/// GH #65: a company that added an account before its first posting still gets the standard chart. Until it has a journal entry the
/// template's missing accounts and roles are added, nothing it made is changed, and every writer of the chart waits for the same
/// company lock. Rows are read as the table owner, so the assertion is about what was written.
/// </summary>
public sealed partial class LedgerChartMergeTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private static readonly string[] AzCodes = ["000", "002", "205", "211", "221", "223", "521", "531", "543", "601", "611", "701", "711", "721", "731"];

    private BffHarness _handler = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _handler = await host.EnsureStartedAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task An_account_added_first_does_not_stop_the_standard_chart()
    {
        await using var company = await CompanyAsync();
        await CreateAccountAsync(company, "999", "Own", "expense");

        await ReceiveAsync(company);

        Assert.Equal([.. AzCodes, "999"], await CodesAsync(company));
        Assert.Equal(1L, await EntriesAsync(company));
        Assert.Equal("221", (await RolesAsync(company))["cash"]);
        var set = await company.PutJsonAsync("/api/ledger/roles/cash", new { accountCode = "221" });
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
    }

    [Fact]
    public async Task A_companys_own_account_on_a_template_code_is_not_changed_or_mapped()
    {
        await using var company = await CompanyAsync();
        await CreateAccountAsync(company, "221", "Seyf", "asset");

        await ReceiveAsync(company);

        Assert.Equal(["Seyf|asset"], await StringsAsync(company, "SELECT name || '|' || type FROM ledger.accounts WHERE code = '221'"));
        var roles = await RolesAsync(company);
        Assert.False(roles.ContainsKey("cash"));
        Assert.Equal("223", roles["bank"]);
        Assert.Equal("211", roles["receivables"]);
    }

    [Fact]
    public async Task A_role_maps_to_a_companys_account_only_with_the_templates_type_and_name()
    {
        await using var company = await CompanyAsync();
        await CreateAccountAsync(company, "221", "Kassa", "asset");
        await CreateAccountAsync(company, "223", "Bank hesablaşma hesabları", "expense");
        await CreateAccountAsync(company, "205", "Goods", "asset");

        await ReceiveAsync(company);

        var roles = await RolesAsync(company);
        Assert.Equal("221", roles["cash"]);
        Assert.Equal("205", roles["inventory"]);
        Assert.False(roles.ContainsKey("bank"));
    }

    [Fact]
    public async Task A_general_vat_mapping_is_not_overridden_by_added_rate_roles()
    {
        await using var company = await CompanyAsync("DE", "EUR");
        await CreateAccountAsync(company, "1790", "Own VAT", "liability");
        var mapped = await company.PutJsonAsync("/api/ledger/roles/vat_output", new { accountCode = "1790" });
        Assert.Equal(HttpStatusCode.OK, mapped.StatusCode);
        var euro = new Currency("EUR");
        var invoice = new SalesInvoicePosted(
            Guid.CreateVersion7(),
            company.Tenant,
            "RE/2026/0001",
            new DateOnly(2026, 12, 10),
            Guid.CreateVersion7(),
            new Money(100.00m, euro),
            new Money(19.00m, euro),
            new Money(119.00m, euro),
            [new SalesPostingLine("goods", "19", new Money(100.00m, euro), new Money(19.00m, euro))],
            Money.Zero(euro),
            null);

        await InvokeAsync(invoice);

        Assert.Equal(
            ["-19.00"],
            await StringsAsync(company, "SELECT (debit - credit)::text FROM ledger.journal_lines WHERE account_code = '1790'"));
        var roles = await RolesAsync(company);
        Assert.Equal("1790", roles["vat_output"]);
        Assert.DoesNotContain("vat_output.19", roles.Keys);
        Assert.DoesNotContain("vat_output.7", roles.Keys);
        Assert.Equal("8400", roles["revenue_goods.19"]);
    }

    [Fact]
    public async Task A_company_with_an_entry_gets_nothing_added()
    {
        await using var company = await CompanyAsync();
        await ReceiveAsync(company);
        await using (var owner = await OwnerAsync())
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"DELETE FROM ledger.account_roles WHERE tenant_id = '{company.Tenant.Value}' AND role = 'bank'; "
                + $"DELETE FROM ledger.accounts WHERE tenant_id = '{company.Tenant.Value}' AND code = '223'",
                Ct);
        }

        await InvokeAsync(CashPayment(company));

        Assert.Equal(2L, await EntriesAsync(company));
        Assert.DoesNotContain("223", await CodesAsync(company));
        Assert.DoesNotContain("bank", (await RolesAsync(company)).Keys);
    }

    [Fact]
    public async Task A_refused_first_posting_leaves_the_chart_as_it_was()
    {
        await using var company = await CompanyAsync();
        await CreateAccountAsync(company, "221", "Seyf", "asset");

        await InvokeAsync(CashPayment(company));

        Assert.Equal(["ledger.role_unmapped"], await StringsAsync(company, "SELECT error_code FROM ledger.posting_failures"));
        Assert.Equal(["221"], await CodesAsync(company));
        Assert.Empty(await RolesAsync(company));
    }

    [Theory]
    [InlineData("create")]
    [InlineData("rename")]
    [InlineData("role")]
    public async Task A_chart_write_waits_for_the_companys_lock(string write)
    {
        await using var company = await CompanyAsync();
        await CreateAccountAsync(company, "998", "Own", "expense");
        await using var holder = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, company.Tenant, Ct);
        await using var transaction = await holder.BeginTransactionAsync(Ct);
        await using (var take = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext(@key))", holder, transaction))
        {
            take.Parameters.AddWithValue("key", company.Tenant.Value.ToString());
            await take.ExecuteNonQueryAsync(Ct);
        }

        var request = write switch
        {
            "create" => company.PostJsonAsync("/api/ledger/accounts", new { code = "997", name = "Waiting", type = "expense" }),
            "rename" => company.PutJsonAsync("/api/ledger/accounts/998", new { name = "Renamed", isActive = true }),
            _ => company.PutJsonAsync("/api/ledger/roles/waiting.role", new { accountCode = "998" }),
        };

        await UntilBlockedAsync(holder.ProcessID, request);
        await transaction.CommitAsync(Ct);

        var response = await request;
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task A_save_conflict_in_the_merge_is_posted_once_more()
    {
        await using var company = await CompanyAsync();
        await using var writer = await UnlockedWriterAsync(company, "221", "Kassa");
        await using var transaction = writer.Transaction;

        var posting = Task.Run(() => InvokeAsync(CashPayment(company)), Ct);
        await UntilBlockedAsync(writer.Connection.ProcessID, posting);
        await transaction.CommitAsync(Ct);
        await posting;

        Assert.Equal(1L, await EntriesAsync(company));
        Assert.Equal(AzCodes, await CodesAsync(company));
        Assert.Equal("221", (await RolesAsync(company))["cash"]);
    }

    [Fact]
    public async Task A_retry_that_meets_a_save_conflict_still_resolves_its_failure()
    {
        await using var company = await CompanyAsync();
        await CreateAccountAsync(company, "221", "Seyf", "asset");
        await InvokeAsync(CashPayment(company));
        var failure = Assert.Single(await StringsAsync(company, "SELECT id::text FROM ledger.posting_failures"));
        var mapped = await company.PutJsonAsync("/api/ledger/roles/cash", new { accountCode = "221" });
        Assert.Equal(HttpStatusCode.OK, mapped.StatusCode);

        await using var writer = await UnlockedWriterAsync(company, "211", "Settlements with customers");
        await using var transaction = writer.Transaction;
        var retry = company.PostJsonAsync($"/api/ledger/posting-failures/{failure}/retry", new { });
        await UntilBlockedAsync(writer.Connection.ProcessID, retry);
        await transaction.CommitAsync(Ct);

        var response = await retry;
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal(1L, await EntriesAsync(company));
        Assert.Empty(await StringsAsync(company, "SELECT id::text FROM ledger.posting_failures WHERE resolved_at IS NULL"));
    }

    private async Task<SalesHarness> CompanyAsync(string country = "AZ", string currency = "AZN")
    {
        var company = SalesHarness.OnHost(_handler, "ledger-merge", country, currency);
        await company.InitializeAsync();
        return company;
    }

    private static async Task CreateAccountAsync(SalesHarness company, string code, string name, string type)
    {
        var created = await company.PostJsonAsync("/api/ledger/accounts", new { code, name, type });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>The company's first posting through a document: a warehouse receipt, inventory against goods not invoiced.</summary>
    private static async Task ReceiveAsync(SalesHarness company)
    {
        var warehouse = await company.CreateWarehouseAsync();
        var product = await company.CreateProductAsync(vatRate: "18");
        await company.TrackedAsync(() => company.ReceiveAsync(warehouse, product, 1m, 10.00m));
    }

    private static PaymentRecorded CashPayment(SalesHarness company) =>
        new(
            Guid.CreateVersion7(),
            company.Tenant,
            Guid.CreateVersion7(),
            new DateOnly(2026, 12, 10),
            "cash",
            new Money(50.00m, new Currency("AZN")),
            null);

    /// <summary>Runs the event's handler inline: the call returns when the posting has committed or been refused.</summary>
    private async Task InvokeAsync(object message)
    {
        await using var scope = _handler.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(message, Ct);
    }

    /// <summary>A writer that does not take the company lock, holding one uncommitted account.</summary>
    private async Task<Writer> UnlockedWriterAsync(SalesHarness company, string code, string name)
    {
        var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, company.Tenant, Ct);
        var transaction = await connection.BeginTransactionAsync(Ct);
        await using var insert = new NpgsqlCommand(
            "INSERT INTO ledger.accounts (id, tenant_id, code, name, type, is_active) VALUES (@id, @tenant, @code, @name, 'asset', true)",
            connection,
            transaction);
        insert.Parameters.AddWithValue("id", Guid.CreateVersion7());
        insert.Parameters.AddWithValue("tenant", company.Tenant.Value);
        insert.Parameters.AddWithValue("code", code);
        insert.Parameters.AddWithValue("name", name);
        await insert.ExecuteNonQueryAsync(Ct);
        return new Writer(connection, transaction);
    }

    private async Task UntilBlockedAsync(int holder, Task blocked)
    {
        await using var watcher = await OwnerAsync();
        await Eventually.UntilAsync(
            async ct =>
            {
                if (blocked.IsCompleted)
                {
                    await blocked;
                    Assert.Fail("The write finished without waiting for the other session.");
                }

                await using var command = new NpgsqlCommand(
                    "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND @holder = ANY(pg_blocking_pids(pid))",
                    watcher);
                command.Parameters.AddWithValue("holder", holder);
                return (long)(await command.ExecuteScalarAsync(ct))!;
            },
            waiting => waiting >= 1,
            "a write waiting on the other session",
            Ct,
            TestTimeouts.Scaled(TimeSpan.FromSeconds(15)));
    }

    private Task<NpgsqlConnection> OwnerAsync() => TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);

    /// <summary>The first column of a query over one of the ledger's tables, narrowed to the company.</summary>
    private async Task<List<string>> StringsAsync(SalesHarness company, string sql)
    {
        var narrowed = sql.Contains(" WHERE ", StringComparison.Ordinal)
            ? $"{sql} AND tenant_id = '{company.Tenant.Value}'"
            : $"{sql} WHERE tenant_id = '{company.Tenant.Value}'";
        await using var owner = await OwnerAsync();
        return [.. await TestDatabase.StringsAsync(owner, narrowed, Ct)];
    }

    private async Task<List<string>> CodesAsync(SalesHarness company) =>
        [.. (await StringsAsync(company, "SELECT code FROM ledger.accounts")).Order(StringComparer.Ordinal)];

    private async Task<Dictionary<string, string>> RolesAsync(SalesHarness company) =>
        (await StringsAsync(company, "SELECT role || '=' || account_code FROM ledger.account_roles"))
            .Select(pair => pair.Split('='))
            .ToDictionary(pair => pair[0], pair => pair[1], StringComparer.Ordinal);

    private async Task<long> EntriesAsync(SalesHarness company) =>
        long.Parse(
            (await StringsAsync(company, "SELECT count(*)::text FROM ledger.journal_entries")).Single(),
            System.Globalization.CultureInfo.InvariantCulture);

    private sealed record Writer(NpgsqlConnection Connection, NpgsqlTransaction Transaction) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => Connection.DisposeAsync();
    }
}
