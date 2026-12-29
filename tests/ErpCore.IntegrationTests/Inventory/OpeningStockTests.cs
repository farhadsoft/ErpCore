using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Infrastructure;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Wolverine;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// Opening stock (<c>POST /api/inventory/opening-stock</c>): what a company has on the day it starts, per warehouse. It is a numbered
/// stock document (<c>IQ</c>) with a chosen date, posted Dr inventory / Cr opening balances, and only for a product the warehouse has
/// never moved.
///
/// The host is shared by the class; every Fact opens its own company, because the Facts assert first numbers and whole journals.
/// </summary>
public sealed partial class OpeningStockTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private const string Route = "/api/inventory/opening-stock";

    private BffHarness _harness = null!;

    private SalesHarness _company = null!;

    private DateOnly _today;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = await host.EnsureStartedAsync(postgres);
        _company = await OpenCompanyAsync("AZ", "AZN");
        _today = await TodayAsync(_company);
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task An_opening_posts_stock_and_one_entry_per_line_on_its_date()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var first = await ProductAsync(_company, "P-1");
        var second = await ProductAsync(_company, "P-2");
        var asOf = _today.AddDays(-10);

        HttpResponseMessage response = null!;
        await _company.TrackedAsync(async () =>
            response = await OpenAsync(_company, warehouse, asOf, Line(first, "5", "10.00"), Line(second, "2.5", "4.0000")));

        var posted = await PostedAsync(response);
        Assert.Equal($"IQ/{_today.Year}/0001", posted.GetProperty("number").GetString());
        Assert.Equal(Iso(asOf), posted.GetProperty("documentDate").GetString());
        Assert.Equal("posted", posted.GetProperty("status").GetString());
        var document = posted.GetProperty("documentId").GetGuid();

        await using var owner = await OwnerAsync();
        Assert.Equal(
            [$"opening|posted|{Iso(asOf)}|{_harness.Clock.UtcNow:yyyy-MM-dd}"],
            await TestDatabase.StringsAsync(
                owner,
                $"SELECT kind || '|' || status || '|' || document_date::text || '|' || (posted_at AT TIME ZONE 'UTC')::date::text FROM inventory.stock_documents WHERE id = '{document}'",
                Ct));
        Assert.Equal(
            [$"opening|5.0000|50.00|{Iso(asOf)} 00:00:00|{Iso(asOf)}", $"opening|2.5000|10.00|{Iso(asOf)} 00:00:00|{Iso(asOf)}"],
            await TestDatabase.StringsAsync(
                owner,
                $"""
                SELECT kind || '|' || round(quantity, 4) || '|' || round(total_cost, 2) || '|' || (occurred_at AT TIME ZONE 'UTC') || '|' || movement_date::text
                  FROM inventory.stock_movements WHERE document_id = '{document}' ORDER BY line_no
                """,
                Ct));

        // Dr 205 goods / Cr 000 opening balances, to the cent, and nothing on 531: no supplier is owed anything.
        Assert.Equal(
            ["205|60.00|0.00", "000|0.00|60.00"],
            await JournalAsync(_company));
        Assert.Equal(
            [$"inventory.opening|{Iso(asOf)}", $"inventory.opening|{Iso(asOf)}"],
            await TestDatabase.StringsAsync(
                owner,
                $"SELECT source_type || '|' || date::text FROM ledger.journal_entries WHERE tenant_id = '{_company.Tenant.Value}'",
                Ct));

        var document1 = await ReadAsync(_company, $"/api/inventory/documents/{document}");
        Assert.Equal("opening", document1.GetProperty("kind").GetString());
        Assert.Equal(JsonValueKind.Null, document1.GetProperty("cancelledAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, document1.GetProperty("cancelledBy").ValueKind);
        Assert.Equal(JsonValueKind.Null, document1.GetProperty("reversalDocumentId").ValueKind);
        var listed = await ReadAsync(_company, "/api/inventory/documents?kind=opening");
        var row = Assert.Single(listed.GetProperty("items").EnumerateArray());
        Assert.Equal(document, row.GetProperty("id").GetGuid());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("cancelledAt").ValueKind);

        // The stock report counts these movements among those the journal has to hold, and finds them there.
        var report = await ReadAsync(_company, "/api/reporting/stock");
        var reconciliation = report.GetProperty("reconciliation");
        Assert.True(reconciliation.GetProperty("matches").GetBoolean(), reconciliation.GetRawText());
        Assert.Equal(0, reconciliation.GetProperty("pendingPostings").GetInt32());
        Assert.Equal(0, reconciliation.GetProperty("unresolvedFailures").GetInt32());

        // "Nothing pending" means something only if the openings are on the list the report looks for in the journal.
        await using var scope = OpenScope();
        var stock = await scope.ServiceProvider.GetRequiredService<IStockQuery>().BooksAsOfAsync(_today, Ct);
        Assert.Equal([10.00m, 50.00m], stock.PostableMovements.Select(movement => movement.TotalCost).Order());
    }

    /// <summary>The series is that of the year of posting, whatever year the chosen date is in.</summary>
    [Fact]
    public async Task A_december_date_entered_in_january_takes_the_januarys_number()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        var clock = new FixedClock(new DateTimeOffset(2027, 1, 5, 8, 0, 0, TimeSpan.Zero));

        // The scope's user is no login, so it has no own employee record to default to: name one.
        var created = await _company.PostJsonAsync("/api/identity/employees", new { name = "Clerk" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var employee = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        await using var scope = OpenScope();
        var stock = ActivatorUtilities.CreateInstance<StockPostingService>(scope.ServiceProvider, clock);
        var documents = ActivatorUtilities.CreateInstance<StockDocumentService>(scope.ServiceProvider, stock, clock);
        var posted = await documents.PostOpeningAsync(
            new StockPosting(StockMovementKinds.Opening, warehouse, null, [new StockPostingLine(product, 1m, 10m)], null),
            new DateOnly(2026, 12, 15),
            employee,
            null,
            Ct);

        Assert.True(posted.IsSuccess, posted.Error?.Message);
        Assert.Equal("IQ/2027/0001", posted.Value.Number);
        Assert.Equal(new DateOnly(2026, 12, 15), posted.Value.DocumentDate);
    }

    [Fact]
    public async Task A_date_outside_2000_to_today_is_refused()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");

        foreach (DateOnly? asOf in new DateOnly?[] { null, _today.AddDays(1), new DateOnly(1999, 12, 31) })
        {
            var refused = await OpenAsync(_company, warehouse, asOf, Line(product, "1", "10.00"));

            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            var body = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
            var code = asOf > _today ? "inventory.opening_date_future" : "inventory.request_invalid";
            Assert.Equal(code, body.GetProperty("code").GetString());
            Assert.True(body.GetProperty("errors").TryGetProperty("/asOf", out _), body.GetRawText());
        }

        await AssertNothingPostedAsync(_company);
        await PostedAsync(await OpenAsync(_company, warehouse, new DateOnly(2000, 1, 1), Line(product, "1", "10.00")));
    }

    [Fact]
    public async Task A_product_the_warehouse_has_moved_is_refused_and_every_such_line_is_named()
    {
        var main = await _company.CreateWarehouseAsync("MAIN");
        var second = await _company.CreateWarehouseAsync("SECOND");
        var received = await ProductAsync(_company, "P-1");
        var fresh = await ProductAsync(_company, "P-2");
        var issued = await ProductAsync(_company, "P-3");
        await _company.ReceiveAsync(main, received, 1m, 10.00m, _company.Today);
        await _company.ReceiveAsync(main, issued, 1m, 10.00m, _company.Today);
        Assert.Equal(
            HttpStatusCode.Created,
            (await _company.PostJsonAsync("/api/inventory/issues", new { warehouseId = main, lines = new[] { new { productId = issued, quantity = "1" } } })).StatusCode);

        var refused = await OpenAsync(_company, main, _today, Line(received, "1", "10.00"), Line(fresh, "1", "10.00"), Line(issued, "1", "10.00"));

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var body = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("inventory.opening_stock_moved", body.GetProperty("code").GetString());
        Assert.Equal(
            ["/lines/0/productId", "/lines/2/productId"],
            body.GetProperty("errors").EnumerateObject().Select(error => error.Name).Order(StringComparer.Ordinal));
        Assert.Equal(
            ["receipt", "issue receipt"],
            body.GetProperty("products").EnumerateArray().Select(product => string.Join(' ', Named(product).Select(named => named.Split(' ')[0]))));

        // Another warehouse has not moved the product, and the refusal before it consumed no number.
        var elsewhere = await PostedAsync(await OpenAsync(_company, second, _today, Line(received, "1", "10.00")));
        Assert.Equal($"IQ/{_today.Year}/0001", elsewhere.GetProperty("number").GetString());

        // An earlier opening is a movement too.
        var again = await OpenAsync(_company, second, _today, Line(received, "1", "10.00"));
        Assert.Equal("inventory.opening_stock_moved", await SalesHarness.CodeOf(again));
    }

    [Fact]
    public async Task Two_openings_of_one_product_at_once_post_once()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");

        var answers = await Task.WhenAll(
            OpenAsync(_company, warehouse, _today, Line(product, "1", "10.00")),
            OpenAsync(_company, warehouse, _today, Line(product, "1", "10.00")));

        Assert.Equal(
            [HttpStatusCode.Created, HttpStatusCode.Conflict],
            answers.Select(answer => answer.StatusCode).Order());
        await using var owner = await OwnerAsync();
        Assert.Equal(1L, await CountAsync(owner, "inventory.stock_movements", _company));
        Assert.Equal(1L, await CountAsync(owner, "inventory.stock_documents", _company));
    }

    [Fact]
    public async Task A_line_without_a_cost_a_repeated_product_and_a_reserved_key_are_refused()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");

        foreach (var (lines, field) in new (object[] Lines, string Field)[]
                 {
                     ([Line(product, "1", "0")], "/lines/0/unitCost"),
                     ([Line(product, "1", null)], "/lines/0/unitCost"),
                     ([Line(product, "0", "10.00")], "/lines/0/quantity"),
                     ([Line(product, "0.00001", "10.00")], "/lines/0/quantity"),
                     ([Line(product, "1", "0.00001")], "/lines/0/unitCost"),
                     ([Line(product, "1", "10.00"), Line(product, "1", "10.00")], "/lines/1/productId"),
                 })
        {
            var refused = await OpenAsync(_company, warehouse, _today, lines);

            var body = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.True(refused.StatusCode == HttpStatusCode.BadRequest, $"{field}: {(int)refused.StatusCode} {body.GetRawText()}");
            Assert.True(body.GetProperty("errors").TryGetProperty(field, out _), $"{field}: {body.GetRawText()}");
        }

        var reserved = await BffHarness.PostJsonAsync(
            _company.Client,
            Route,
            new { warehouseId = warehouse, asOf = Iso(_today), sourceKey = "sales:invoice:1", lines = new[] { Line(product, "1", "10.00") } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, reserved.StatusCode);
        Assert.Equal("inventory.source_key_reserved", await SalesHarness.CodeOf(reserved));

        await AssertNothingPostedAsync(_company);
    }

    [Theory]
    [InlineData("PL", "PLN")]
    [InlineData("DE", "EUR")]
    public async Task A_company_outside_azerbaijan_and_ukraine_is_refused(string country, string currency)
    {
        await using var company = await OpenCompanyAsync(country, currency);
        var warehouse = await company.CreateWarehouseAsync();
        var product = await ProductAsync(company, "P-1", country == "PL" ? "23" : "19");

        var refused = await OpenAsync(company, warehouse, await TodayAsync(company), Line(product, "1", "10.00"));

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("inventory.opening_country_unsupported", await SalesHarness.CodeOf(refused));
        await AssertNothingPostedAsync(company);
    }

    [Fact]
    public async Task A_ukrainian_company_posts_against_its_opening_balances_account()
    {
        await using var company = await OpenCompanyAsync("UA", "UAH");
        var warehouse = await company.CreateWarehouseAsync();
        var product = await ProductAsync(company, "P-1", "20");

        await company.TrackedAsync(async () =>
            await PostedAsync(await OpenAsync(company, warehouse, await TodayAsync(company), Line(product, "3", "7.00"))));

        Assert.Equal(["281|21.00|0.00", "000|0.00|21.00"], await JournalAsync(company));
    }

    /// <summary>With an entry the chart is only topped up; without one the template is merged in. Either way there is one 000.</summary>
    [Theory]
    [InlineData("entry")]
    [InlineData("no-entry-own-account")]
    [InlineData("no-entry-empty-chart")]
    public async Task A_company_with_or_without_a_journal_entry_gets_the_opening_account_once(string chart)
    {
        var main = await _company.CreateWarehouseAsync("MAIN");
        var second = await _company.CreateWarehouseAsync("SECOND");
        var product = await ProductAsync(_company, "P-1");
        await using var owner = await OwnerAsync();
        var tenant = _company.Tenant.Value;
        if (chart == "entry")
        {
            await ImportChartAsync(main);
            await TestDatabase.ExecuteAsync(owner, $"DELETE FROM ledger.account_roles WHERE tenant_id = '{tenant}' AND role = 'opening_balance'", Ct);
            await TestDatabase.ExecuteAsync(owner, $"DELETE FROM ledger.accounts WHERE tenant_id = '{tenant}' AND code = '000'", Ct);
        }
        else if (chart == "no-entry-own-account")
        {
            Assert.Equal(
                HttpStatusCode.Created,
                (await _company.PostJsonAsync("/api/ledger/accounts", new { code = "999", name = "Own", type = "expense" })).StatusCode);
        }

        foreach (var warehouse in new[] { main, second })
        {
            await _company.TrackedAsync(async () =>
                await PostedAsync(await OpenAsync(_company, warehouse, _today, Line(product, "1", "10.00"))));
        }

        Assert.Equal(
            ["000|equity|İlkin qalıqlar (köməkçi)"],
            await TestDatabase.StringsAsync(owner, $"SELECT code || '|' || type || '|' || name FROM ledger.accounts WHERE tenant_id = '{tenant}' AND code = '000'", Ct));
        Assert.Equal(
            ["000"],
            await TestDatabase.StringsAsync(owner, $"SELECT account_code FROM ledger.account_roles WHERE tenant_id = '{tenant}' AND role = 'opening_balance'", Ct));
        Assert.Equal(
            2L,
            await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM ledger.journal_lines WHERE tenant_id = '{tenant}' AND account_code = '000'", Ct));
    }

    [Fact]
    public async Task Before_the_first_entry_a_companys_own_account_on_the_opening_code_is_refused_up_front()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        Assert.Equal(
            HttpStatusCode.Created,
            (await _company.PostJsonAsync("/api/ledger/accounts", new { code = "000", name = "Mine", type = "asset" })).StatusCode);

        var refused = await OpenAsync(_company, warehouse, _today, Line(product, "1", "10.00"));

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("inventory.opening_chart_unready", await SalesHarness.CodeOf(refused));
        await AssertNothingPostedAsync(_company);
    }

    [Fact]
    public async Task An_account_the_company_mapped_to_opening_balances_is_kept()
    {
        var main = await _company.CreateWarehouseAsync("MAIN");
        var product = await ProductAsync(_company, "P-1");
        await ImportChartAsync(main);
        var second = await _company.CreateWarehouseAsync("SECOND");

        Assert.Equal(
            HttpStatusCode.Created,
            (await _company.PostJsonAsync("/api/ledger/accounts", new { code = "3991", name = "Own opening", type = "equity", parentCode = (string?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _company.PutJsonAsync("/api/ledger/roles/opening_balance", new { accountCode = "3991" })).StatusCode);

        await _company.TrackedAsync(async () =>
            await PostedAsync(await OpenAsync(_company, second, _today, Line(product, "1", "12.00"))));

        await using var owner = await OwnerAsync();
        Assert.Equal(
            ["3991"],
            await TestDatabase.StringsAsync(
                owner,
                $"""
                SELECT l.account_code FROM ledger.journal_lines l JOIN ledger.journal_entries e ON e.id = l.entry_id
                 WHERE e.tenant_id = '{_company.Tenant.Value}' AND e.source_type = 'inventory.opening' AND l.credit > 0
                """,
                Ct));
    }

    [Fact]
    public async Task A_chart_that_uses_the_code_itself_is_refused_before_anything_is_posted()
    {
        var main = await _company.CreateWarehouseAsync("MAIN");
        var second = await _company.CreateWarehouseAsync("SECOND");
        var product = await ProductAsync(_company, "P-1");
        await ImportChartAsync(main);
        await using var owner = await OwnerAsync();
        await TestDatabase.ExecuteAsync(
            owner,
            $"DELETE FROM ledger.account_roles WHERE tenant_id = '{_company.Tenant.Value}' AND role = 'opening_balance'",
            Ct);

        var refused = await OpenAsync(_company, second, _today, Line(product, "1", "10.00"));

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("inventory.opening_chart_unready", await SalesHarness.CodeOf(refused));
        Assert.Equal(
            0L,
            await TestDatabase.CountAsync(
                owner,
                $"SELECT count(*) FROM inventory.stock_documents WHERE tenant_id = '{_company.Tenant.Value}' AND kind = 'opening'",
                Ct));
        Assert.Equal(
            0L,
            await TestDatabase.CountAsync(
                owner,
                $"SELECT count(*) FROM inventory.stock_movements WHERE tenant_id = '{_company.Tenant.Value}' AND warehouse_id = '{second}'",
                Ct));
    }

    /// <summary>The other refusals of the chart (plan section 4, rule 8): each is found before any stock is written.</summary>
    [Theory]
    [InlineData("inventory-role-unmapped", "maps no account to the role 'inventory'")]
    [InlineData("inventory-account-inactive", "is not an active account")]
    [InlineData("opening-balance-account-inactive", "is not an active account")]
    public async Task A_chart_that_cannot_take_the_entry_is_refused_before_anything_is_posted(string fault, string said)
    {
        var main = await _company.CreateWarehouseAsync("MAIN");
        var second = await _company.CreateWarehouseAsync("SECOND");
        var product = await ProductAsync(_company, "P-1");
        await ImportChartAsync(main);
        await using var owner = await OwnerAsync();
        var tenant = _company.Tenant.Value;
        var role = fault == "opening-balance-account-inactive" ? "opening_balance" : "inventory";
        var code = Assert.Single(await TestDatabase.StringsAsync(
            owner, $"SELECT account_code FROM ledger.account_roles WHERE tenant_id = '{tenant}' AND role = '{role}'", Ct));
        Assert.Equal(1, await TestDatabase.ExecuteAsync(
            owner,
            fault == "inventory-role-unmapped"
                ? $"DELETE FROM ledger.account_roles WHERE tenant_id = '{tenant}' AND role = '{role}'"
                : $"UPDATE ledger.accounts SET is_active = false WHERE tenant_id = '{tenant}' AND code = '{code}'",
            Ct));

        var refused = await OpenAsync(_company, second, _today, Line(product, "1", "10.00"));

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var body = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("inventory.opening_chart_unready", body.GetProperty("code").GetString());
        var title = body.GetProperty("title").GetString()!;
        Assert.Contains(said, title, StringComparison.Ordinal);
        if (fault != "inventory-role-unmapped")
        {
            Assert.Contains($"'{code}'", title, StringComparison.Ordinal);
        }

        Assert.Equal(
            0L,
            await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM inventory.stock_documents WHERE tenant_id = '{tenant}' AND kind = 'opening'", Ct));
        Assert.Equal(
            0L,
            await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM inventory.stock_movements WHERE tenant_id = '{tenant}' AND warehouse_id = '{second}'", Ct));
    }

    [Fact]
    public async Task The_journal_refuses_to_reverse_an_opening_entry_by_hand()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        await _company.TrackedAsync(async () =>
            await PostedAsync(await OpenAsync(_company, warehouse, _today, Line(product, "1", "10.00"))));
        await using var owner = await OwnerAsync();
        var entry = Assert.Single(await TestDatabase.StringsAsync(
            owner,
            $"SELECT id::text FROM ledger.journal_entries WHERE tenant_id = '{_company.Tenant.Value}' AND source_type = 'inventory.opening'",
            Ct));

        var refused = await _company.PostJsonAsync($"/api/ledger/entries/{entry}/reverse", new { date = Iso(_today) });

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("ledger.opening_not_reversible", await SalesHarness.CodeOf(refused));
        Assert.Equal(1L, await CountAsync(owner, "ledger.journal_entries", _company));
    }

    /// <summary>A chart changed between the check and the posting leaves a recorded failure, and the existing retry posts it once.</summary>
    [Fact]
    public async Task A_refused_opening_entry_is_recorded_and_the_retry_posts_it_on_its_date()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        await ImportChartAsync(warehouse);
        Assert.Equal(
            HttpStatusCode.Created,
            (await _company.PostJsonAsync("/api/ledger/accounts", new { code = "3992", name = "Off", type = "equity", parentCode = (string?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _company.PutJsonAsync("/api/ledger/roles/opening_balance", new { accountCode = "3992" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _company.PutJsonAsync("/api/ledger/accounts/3992", new { name = "Off", isActive = false })).StatusCode);

        var asOf = _today.AddDays(-3);
        var movement = Guid.CreateVersion7();
        var message = new StockMoved(
            movement, _company.Tenant, Guid.CreateVersion7(), StockMovementKinds.Opening, warehouse, Guid.CreateVersion7(), 1m,
            new Money(10.00m, new Currency("AZN")), _harness.Clock.UtcNow, null, null, asOf);
        await using (var scope = _harness.Factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(message, Ct);
        }

        var failures = await ReadAsync(_company, "/api/ledger/posting-failures?unresolved=true");
        var failure = Assert.Single(failures.EnumerateArray());
        Assert.Equal("inventory.opening", failure.GetProperty("sourceType").GetString());

        Assert.Equal(HttpStatusCode.OK, (await _company.PutJsonAsync("/api/ledger/accounts/3992", new { name = "Off", isActive = true })).StatusCode);
        var retried = await _company.PostJsonAsync($"/api/ledger/posting-failures/{failure.GetProperty("id").GetGuid()}/retry", new { });
        Assert.True(retried.IsSuccessStatusCode, await retried.Content.ReadAsStringAsync(Ct));

        await using var owner = await OwnerAsync();
        Assert.Equal(
            [$"inventory.opening|{Iso(asOf)}"],
            await TestDatabase.StringsAsync(
                owner,
                $"SELECT source_type || '|' || date::text FROM ledger.journal_entries WHERE tenant_id = '{_company.Tenant.Value}' AND source_event_id = '{movement}'",
                Ct));
        Assert.Equal(0, (await ReadAsync(_company, "/api/ledger/posting-failures?unresolved=true")).GetArrayLength());
    }

    [Fact]
    public async Task Opening_stock_asks_its_own_permission_and_shows_cost_only_with_cost_read()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        var body = new { warehouseId = warehouse, asOf = Iso(_today), lines = new[] { Line(product, "1", "10.00") } };
        using var writer = await MemberAsync(InventoryPermissions.Read, InventoryPermissions.Write);
        using var opener = await MemberAsync(InventoryPermissions.Read, InventoryPermissions.Opening);

        Assert.Equal(HttpStatusCode.Forbidden, (await BffHarness.PostJsonAsync(writer, Route, body)).StatusCode);
        await AssertNothingPostedAsync(_company);

        var posted = await PostedAsync(await BffHarness.PostJsonAsync(opener, Route, body));
        var movement = Assert.Single(posted.GetProperty("movements").EnumerateArray());
        Assert.False(movement.TryGetProperty("unitCost", out _), posted.GetRawText());
        Assert.False(movement.TryGetProperty("totalCost", out _), posted.GetRawText());

        var document = await opener.GetFromJsonAsync<JsonElement>($"/api/inventory/documents/{posted.GetProperty("documentId").GetGuid()}", Ct);
        var line = Assert.Single(document.GetProperty("lines").EnumerateArray());
        Assert.False(line.TryGetProperty("unitCost", out _), document.GetRawText());
        Assert.False(line.TryGetProperty("totalCost", out _), document.GetRawText());
    }

    /// <summary>Only the route above creates opening stock, and only it carries a date.</summary>
    [Fact]
    public async Task The_stock_contract_refuses_both_kinds_and_a_receipt_takes_no_date()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");

        await using (var scope = OpenScope())
        {
            var stock = scope.ServiceProvider.GetRequiredService<IStockService>();
            foreach (var kind in new[] { StockMovementKinds.Opening, StockMovementKinds.OpeningCancel })
            {
                var refused = await stock.PostAsync(
                    new StockPosting(kind, warehouse, null, [new StockPostingLine(product, 1m, 10m)], null),
                    transaction: null,
                    Ct);
                Assert.Equal("inventory.posting_invalid", refused.Error?.Code);
            }
        }

        await AssertNothingPostedAsync(_company);

        var received = await PostedAsync(await BffHarness.PostJsonAsync(
            _company.Client,
            "/api/inventory/receipts",
            new { warehouseId = warehouse, asOf = "2001-01-01", lines = new[] { Line(product, "1", "10.00") } }));
        Assert.Equal(Iso(_today), received.GetProperty("documentDate").GetString());

        var issued = await PostedAsync(await BffHarness.PostJsonAsync(
            _company.Client,
            "/api/inventory/issues",
            new { warehouseId = warehouse, asOf = "2001-01-01", lines = new[] { new { productId = product, quantity = "1" } } }));
        Assert.Equal(Iso(_today), issued.GetProperty("documentDate").GetString());
    }

    [Fact]
    public async Task A_company_sees_and_opens_only_its_own()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        var document = (await PostedAsync(await OpenAsync(_company, warehouse, _today, Line(product, "1", "10.00"))))
            .GetProperty("documentId").GetGuid();
        await using var stranger = await OpenCompanyAsync("AZ", "AZN");

        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Client.GetAsync($"/api/inventory/documents/{document}", Ct)).StatusCode);
        Assert.Empty((await ReadAsync(stranger, "/api/inventory/documents?kind=opening")).GetProperty("items").EnumerateArray());
        // The product is the stranger's own, so the other company's warehouse is the only thing wrong.
        var own = await ProductAsync(stranger, "P-1");
        var refused = await OpenAsync(stranger, warehouse, _today, Line(own, "1", "10.00"));
        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        Assert.Equal("inventory.warehouse_not_found", await SalesHarness.CodeOf(refused));
        await AssertNothingPostedAsync(stranger);
    }

    [Fact]
    public async Task A_first_posting_that_commits_while_the_opening_is_checked_does_not_get_it_refused()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        await using var posting = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var transaction = await posting.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(posting, "LOCK TABLE ledger.account_roles IN ACCESS EXCLUSIVE MODE", Ct);
        var holder = (int)await TestDatabase.CountAsync(posting, "SELECT pg_backend_pid()::bigint", Ct);

        // The check has seen no entry and no account, and now waits to read the roles.
        var opening = OpenAsync(_company, warehouse, _today, Line(product, "1", "10.00"));
        await using var watcher = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await Eventually.UntilAsync(
            async _ => await TestDatabase.CountAsync(
                watcher,
                $"SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND {holder} = ANY(pg_blocking_pids(pid))",
                Ct),
            waiting => waiting > 0,
            "the opening waiting to read the roles",
            Ct,
            TestTimeouts.Scaled(TimeSpan.FromSeconds(15)),
            describe: waiting => $"waiting backends={waiting}");

        var tenant = _company.Tenant.Value;
        foreach (var (code, type, role) in new[] { ("205", "asset", "inventory"), ("000", "equity", "opening_balance") })
        {
            await TestDatabase.ExecuteAsync(
                posting,
                $"INSERT INTO ledger.accounts (id, tenant_id, code, name, type, is_active) VALUES ('{Guid.CreateVersion7()}', '{tenant}', '{code}', '{code}', '{type}', true)",
                Ct);
            await TestDatabase.ExecuteAsync(
                posting,
                $"INSERT INTO ledger.account_roles (id, tenant_id, role, account_code) VALUES ('{Guid.CreateVersion7()}', '{tenant}', '{role}', '{code}')",
                Ct);
        }

        await TestDatabase.ExecuteAsync(
            posting,
            $"INSERT INTO ledger.journal_entries (id, tenant_id, date, description, source_type, source_event_id, posted_at) VALUES ('{Guid.CreateVersion7()}', '{tenant}', current_date, 'first', 'test', '{Guid.CreateVersion7()}', now())",
            Ct);
        await transaction.CommitAsync(Ct);

        await PostedAsync(await opening);
    }

    [Fact]
    public async Task The_cancel_columns_are_only_for_an_opening_or_a_receipt_and_never_change_once_set()
    {
        var warehouse = await _company.CreateWarehouseAsync();
        var product = await ProductAsync(_company, "P-1");
        var receipt = (await PostedAsync(await BffHarness.PostJsonAsync(
            _company.Client,
            "/api/inventory/receipts",
            new { warehouseId = warehouse, lines = new[] { Line(product, "1", "10.00") } }))).GetProperty("documentId").GetGuid();
        var issue = (await PostedAsync(await BffHarness.PostJsonAsync(
            _company.Client,
            "/api/inventory/issues",
            new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity = "1" } } }))).GetProperty("documentId").GetGuid();
        var other = await _company.CreateWarehouseAsync("SECOND");
        var opening = (await PostedAsync(await OpenAsync(_company, other, _today, Line(product, "1", "10.00"))))
            .GetProperty("documentId").GetGuid();
        var cancel = $"cancelled_at = now(), cancelled_by = '{Guid.CreateVersion7()}', reversal_document_id = '{Guid.CreateVersion7()}'";

        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _company.Tenant, Ct);
        await RefusedAsync(app, $"UPDATE inventory.stock_documents SET {cancel} WHERE id = '{issue}'", PostgresErrorCodes.CheckViolation);
        await RefusedAsync(app, $"UPDATE inventory.stock_documents SET cancelled_at = now() WHERE id = '{opening}'", PostgresErrorCodes.CheckViolation);

        Assert.Equal(1, await TestDatabase.ExecuteAsync(app, $"UPDATE inventory.stock_documents SET {cancel} WHERE id = '{opening}'", Ct));
        foreach (var change in new[]
                 {
                     cancel,
                     "cancelled_at = NULL, cancelled_by = NULL, reversal_document_id = NULL",
                 })
        {
            await RefusedAsync(app, $"UPDATE inventory.stock_documents SET {change} WHERE id = '{opening}'", PostgresErrorCodes.RestrictViolation);
        }
    }

    private static async Task RefusedAsync(NpgsqlConnection connection, string sql, string state)
    {
        var refused = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(connection, sql, Ct));
        Assert.True(refused.SqlState == state, $"{sql}: {refused.SqlState} {refused.MessageText}");
    }

    private async Task<SalesHarness> OpenCompanyAsync(string country, string currency, string? taxId = null)
    {
        var company = SalesHarness.OnHost(_harness, "opening", country, currency, taxId);
        await company.InitializeAsync();
        return company;
    }

    private static async Task<DateOnly> TodayAsync(SalesHarness company) =>
        DateOnly.ParseExact(
            (await ReadAsync(company, "/api/identity/company/calendar")).GetProperty("today").GetString()!,
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture);

    private static Task<Guid> ProductAsync(SalesHarness company, string code, string vatRate = "18") =>
        company.CreateProductAsync(code, vatRate: vatRate);

    /// <summary>A receipt is enough to import the company's chart; its movement is posted by the time this returns.</summary>
    private async Task ImportChartAsync(Guid warehouse)
    {
        var product = await ProductAsync(_company, "CHART");
        await _company.TrackedAsync(() => _company.ReceiveAsync(warehouse, product, 1m, 1.00m, _company.Today));
    }

    private static object Line(Guid product, string quantity, string? unitCost) => new { productId = product, quantity, unitCost };

    private static Task<HttpResponseMessage> OpenAsync(SalesHarness company, Guid warehouse, DateOnly? asOf, params object[] lines) =>
        BffHarness.PostJsonAsync(
            company.Client,
            Route,
            new { warehouseId = warehouse, asOf = asOf is { } date ? Iso(date) : null, lines });

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static async Task<JsonElement> ReadAsync(SalesHarness company, string path)
    {
        var response = await company.Client.GetAsync(path, Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path}: {(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static async Task<JsonElement> PostedAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    /// <summary>The company's journal as account, debit and credit sums.</summary>
    private async Task<List<string>> JournalAsync(SalesHarness company)
    {
        await using var owner = await OwnerAsync();
        return await TestDatabase.StringsAsync(
            owner,
            $"""
            SELECT account_code || '|' || round(sum(debit), 2) || '|' || round(sum(credit), 2)
              FROM ledger.journal_lines WHERE tenant_id = '{company.Tenant.Value}'
             GROUP BY account_code ORDER BY sum(debit) DESC, account_code
            """,
            Ct);
    }

    private async Task AssertNothingPostedAsync(SalesHarness company)
    {
        await using var owner = await OwnerAsync();
        Assert.Equal(0L, await CountAsync(owner, "inventory.stock_movements", company));
        Assert.Equal(0L, await CountAsync(owner, "inventory.stock_documents", company));
    }

    private static Task<long> CountAsync(NpgsqlConnection owner, string table, SalesHarness company) =>
        TestDatabase.CountAsync(owner, $"SELECT count(*) FROM {table} WHERE tenant_id = '{company.Tenant.Value}'", Ct);

    private Task<NpgsqlConnection> OwnerAsync() => TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);

    private AsyncServiceScope OpenScope()
    {
        var scope = _harness.Factory.Services.CreateAsyncScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<TenantContext>();
        tenantContext.Current = _company.Tenant;
        tenantContext.UserId = Guid.CreateVersion7();
        return scope;
    }

    /// <summary>A member whose only role, made for the test, holds exactly <paramref name="permissions"/>.</summary>
    private async Task<HttpClient> MemberAsync(params string[] permissions)
    {
        var role = $"r-{Guid.NewGuid():N}";
        await using (var owner = await OwnerAsync())
        {
            await TestDatabase.ExecuteAsync(
                owner,
                $"INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES (gen_random_uuid(), '{_company.Tenant.Value}', '{role}')",
                Ct);
            foreach (var permission in permissions)
            {
                await TestDatabase.ExecuteAsync(
                    owner,
                    $"INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) SELECT id, '{permission}', tenant_id FROM identity.tenant_roles WHERE name = '{role}'",
                    Ct);
            }
        }

        var email = $"opening-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(_company.Client, email, new[] { role })).StatusCode);
        await _company.Handler.AcceptInvitationAsync(_company.Client, email);
        var browser = _company.Handler.NewBrowser();
        await BffHarness.LoginAsync(browser, email);
        return browser;
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }
}
