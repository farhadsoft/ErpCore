using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Inventory.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// The goods states in the stock core (plan 58, part A, PR S2): the parts of a balance by state, the rules of a take, the company switch
/// and the report's check line. No route switches states on or changes a state yet, so these tests set the switch and split the balances
/// in the database, as the plan says.
/// </summary>
public sealed class StockStatePartsTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private const string Issues = "/api/inventory/issues";

    private const string Transfers = "/api/inventory/transfers";

    private const string Receipts = "/api/inventory/receipts";

    private const string Opening = "/api/inventory/opening-stock";

    private BffHarness _harness = null!;

    private SalesHarness _company = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Guid Tenant => _company.Tenant.Value;

    public async ValueTask InitializeAsync()
    {
        _harness = await host.EnsureStartedAsync(postgres);
        _company = SalesHarness.OnHost(_harness, "parts");
        await _company.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task A_company_without_states_gets_no_part_and_no_new_field()
    {
        var main = await _company.CreateWarehouseAsync();
        var second = await _company.CreateWarehouseAsync("SECOND");
        var product = await _company.CreateProductAsync();

        var received = await PostedAsync(Receipts, Receipt(main, product, "10", "10.00"));
        var issued = await PostedAsync(Issues, Take(main, (product, "2", null)));
        var moved = await PostedAsync(Transfers, Transfer(main, second, (product, "3", null)));
        await CountAsync(main, product, "4");
        await SellAsync(main, product, 1m);

        foreach (var answer in (JsonElement[])[received, issued, moved, await DocumentAsync(issued), await MovementsAsync(product)])
        {
            Assert.DoesNotContain("stateId", answer.GetRawText(), StringComparison.Ordinal);
        }

        Assert.Equal(3m, await _company.StockAsync(main, product));
        Assert.Empty(await OwnerRowsAsync($"SELECT id::text FROM inventory.stock_balance_parts WHERE tenant_id = '{Tenant}'"));
        Assert.Empty(await OwnerRowsAsync($"SELECT id::text FROM inventory.stock_movements WHERE tenant_id = '{Tenant}' AND state_id IS NOT NULL"));
        Assert.False((await ReconciliationAsync()).TryGetProperty("partsCheck", out _));

        // The refusal of a short New reads as before: no state, no list of the others.
        var refused = await RefusedAsync(Issues, Take(main, (product, "4", null)), "inventory.insufficient_stock");
        Assert.DoesNotContain("state", refused.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Switching_states_on_writes_no_part_until_another_state_arrives()
    {
        var main = await _company.CreateWarehouseAsync();
        var second = await _company.CreateWarehouseAsync("SECOND");
        var product = await _company.CreateProductAsync();
        var defective = await StateAsync("Defective");
        await SwitchOnAsync();

        await _company.ReceiveAsync(main, product, 10m, 10.00m);
        await PostedAsync(Issues, Take(main, (product, "1", null)));
        await PostedAsync(Transfers, Transfer(main, second, (product, "4", null)));
        Assert.Empty(await OwnerRowsAsync($"SELECT id::text FROM inventory.stock_balance_parts WHERE tenant_id = '{Tenant}'"));

        // Goods in another state arrive at a balance that has no part yet: New takes what the balance held, the state takes what came.
        await SplitAsync(main, product, newQuantity: 4m, defective, quantity: 1m);
        await PostedAsync(Transfers, Transfer(main, second, (product, "1", defective)));

        Assert.Equal(["Defective|1", "New|4"], await PartsAsync(second, product));
        Assert.Equal(["Defective|0", "New|4"], await PartsAsync(main, product));
        Assert.Equal(5m, await _company.StockAsync(second, product));
    }

    [Fact]
    public async Task The_parts_add_up_to_the_balance_after_every_posting()
    {
        var main = await _company.CreateWarehouseAsync();
        var second = await _company.CreateWarehouseAsync("SECOND");
        var product = await _company.CreateProductAsync();
        var defective = await StateAsync("Defective");
        await SwitchOnAsync();
        await _company.ReceiveAsync(main, product, 10m, 10.00m);
        await SplitAsync(main, product, newQuantity: 7m, defective, quantity: 3m);

        await _company.ReceiveAsync(main, product, 5m, 10.00m);
        Assert.Equal(["Defective|3", "New|12"], await PartsAsync(main, product));

        await PostedAsync(Issues, Take(main, (product, "2", null), (product, "1", defective)));
        Assert.Equal(["Defective|2", "New|10"], await PartsAsync(main, product));

        await PostedAsync(Transfers, Transfer(main, second, (product, "1", defective), (product, "2", null)));
        Assert.Equal(["Defective|1", "New|8"], await PartsAsync(main, product));
        Assert.Equal(["Defective|1", "New|2"], await PartsAsync(second, product));

        // A count counts the whole balance in this slice: 6 of the 9 puts the difference on New.
        await CountAsync(main, product, "6");
        Assert.Equal(["Defective|1", "New|5"], await PartsAsync(main, product));

        var invoice = await SellAsync(main, product, 2m);
        Assert.Equal(["Defective|1", "New|3"], await PartsAsync(main, product));

        await CreditAsync(invoice, "1");
        Assert.Equal(["Defective|1", "New|4"], await PartsAsync(main, product));

        Assert.Equal(5m, await _company.StockAsync(main, product));
        Assert.Equal(3m, await _company.StockAsync(second, product));
        var check = (await ReconciliationAsync()).GetProperty("partsCheck");
        Assert.True(check.GetProperty("matches").GetBoolean(), check.GetRawText());
        Assert.Equal(0, check.GetProperty("mismatched").GetInt32());

        // A part that no longer adds up is counted.
        await OwnerExecuteAsync($"UPDATE inventory.stock_balance_parts SET quantity = quantity + 1 WHERE tenant_id = '{Tenant}' AND warehouse_id = '{second}' AND state_id = '{defective}'");
        check = (await ReconciliationAsync()).GetProperty("partsCheck");
        Assert.False(check.GetProperty("matches").GetBoolean());
        Assert.Equal(1, check.GetProperty("mismatched").GetInt32());
    }

    [Fact]
    public async Task A_count_above_the_total_adds_the_difference_to_New()
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var defective = await StateAsync("Defective");
        await SwitchOnAsync();
        await _company.ReceiveAsync(main, product, 10m, 10.00m);
        await SplitAsync(main, product, newQuantity: 7m, defective, quantity: 3m);

        await CountAsync(main, product, "12");

        Assert.Equal(["Defective|3", "New|9"], await PartsAsync(main, product));
        Assert.Equal(12m, await _company.StockAsync(main, product));
    }

    [Fact]
    public async Task A_count_short_by_more_than_New_holds_is_refused_while_another_state_holds_goods()
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var defective = await StateAsync("Defective");
        await SwitchOnAsync();
        await _company.ReceiveAsync(main, product, 10m, 10.00m);
        await SplitAsync(main, product, newQuantity: 1m, defective, quantity: 9m);
        var draft = await PostedAsync("/api/inventory/counts", new { warehouseId = main, lines = new[] { new { productId = product, countedQuantity = "5" } } });

        // The count takes 5: the total has them, New has 1.
        var refused = await RefusedAsync($"/api/inventory/counts/{draft.GetProperty("id").GetGuid()}/post", new { }, "inventory.insufficient_stock");

        Assert.Equal("1", refused.GetProperty("available").GetString());
        Assert.Equal("5", refused.GetProperty("requested").GetString());
        Assert.Equal(["Defective|9", "New|1"], await PartsAsync(main, product));
        Assert.Equal(10m, await _company.StockAsync(main, product));
    }

    [Fact]
    public async Task An_opening_and_its_cancel_keep_the_parts_and_the_cancel_needs_the_stock_in_New()
    {
        // Opening stock is offered in Azerbaijan and Ukraine only.
        await _company.DisposeAsync();
        _company = SalesHarness.OnHost(_harness, "parts-opening", "AZ", "AZN", taxId: null);
        await _company.InitializeAsync();
        var main = await _company.CreateWarehouseAsync();
        var cancelledProduct = await _company.CreateProductAsync(vatRate: "18");
        var keptProduct = await _company.CreateProductAsync("P-2", vatRate: "18");
        var defective = await StateAsync("Defective");
        await SwitchOnAsync();
        var cancelled = await OpenAsync(main, cancelledProduct);
        var kept = await OpenAsync(main, keptProduct);
        await SplitAsync(main, cancelledProduct, newQuantity: 10m, defective, quantity: 0m);
        await SplitAsync(main, keptProduct, newQuantity: 3m, defective, quantity: 7m);

        var done = await _company.PostJsonAsync($"{Opening}/{cancelled}/cancel", new { });
        Assert.True(done.StatusCode == HttpStatusCode.OK, await done.Content.ReadAsStringAsync(Ct));
        Assert.Equal(["Defective|0", "New|0"], await PartsAsync(main, cancelledProduct));
        Assert.Equal(0m, await _company.StockAsync(main, cancelledProduct));

        // The total is there, but 7 of it are no longer New, and the company allows stock below zero: the cancel is refused all the same.
        Assert.Equal(HttpStatusCode.OK, (await _company.PutJsonAsync("/api/inventory/settings", new { allowNegativeStock = true })).StatusCode);
        var refused = await RefusedAsync($"{Opening}/{kept}/cancel", new { }, "inventory.insufficient_stock");
        Assert.Equal("3", refused.GetProperty("available").GetString());
        Assert.Contains("Defective 7", refused.GetProperty("title").GetString(), StringComparison.Ordinal);
        Assert.Equal(["Defective|7", "New|3"], await PartsAsync(main, keptProduct));
        Assert.Equal(10m, await _company.StockAsync(main, keptProduct));
    }

    [Fact]
    public async Task An_issue_of_a_state_costs_the_product_s_average_and_names_the_state()
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var defective = await StateAsync("Defective");
        await SwitchOnAsync();
        await _company.ReceiveAsync(main, product, 10m, 10.00m);
        await _company.ReceiveAsync(main, product, 10m, 20.00m);
        await SplitAsync(main, product, newQuantity: 15m, defective, quantity: 5m);

        var issued = await PostedAsync(Issues, Take(main, (product, "2", defective)));

        var movement = Assert.Single(issued.GetProperty("movements").EnumerateArray());
        Assert.Equal(30.00m, Math.Abs(SalesHarness.Amount(movement.GetProperty("totalCost").GetProperty("amount"))));
        Assert.Equal(defective, movement.GetProperty("stateId").GetGuid());
        var line = Assert.Single((await DocumentAsync(issued)).GetProperty("lines").EnumerateArray());
        Assert.Equal(defective, line.GetProperty("stateId").GetGuid());
        Assert.Contains(defective.ToString(), (await MovementsAsync(product)).GetRawText(), StringComparison.Ordinal);
        Assert.Equal(18m, await _company.StockAsync(main, product));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_state_other_than_New_is_never_taken_below_zero(bool allowNegativeStock)
    {
        var main = await _company.CreateWarehouseAsync();
        var second = await _company.CreateWarehouseAsync("SECOND");
        var product = await _company.CreateProductAsync();
        var defective = await StateAsync("Defective");
        await SwitchOnAsync();
        Assert.Equal(HttpStatusCode.OK, (await _company.PutJsonAsync("/api/inventory/settings", new { allowNegativeStock })).StatusCode);
        await _company.ReceiveAsync(main, product, 10m, 10.00m);
        await SplitAsync(main, product, newQuantity: 8m, defective, quantity: 2m);

        foreach (var (path, body) in ((string, object)[])[
            (Issues, Take(main, (product, "3", defective))),
            (Transfers, Transfer(main, second, (product, "3", defective)))])
        {
            var refused = await RefusedAsync(path, body, "inventory.insufficient_stock");
            Assert.Equal("2", refused.GetProperty("available").GetString());
            Assert.Equal("3", refused.GetProperty("requested").GetString());
            Assert.Equal(defective, refused.GetProperty("stateId").GetGuid());
            Assert.Equal("Defective", refused.GetProperty("stateName").GetString());
            var other = Assert.Single(refused.GetProperty("otherStates").EnumerateArray());
            Assert.Equal(JsonValueKind.Null, other.GetProperty("stateId").ValueKind);
            Assert.Equal("New", other.GetProperty("stateName").GetString());
            Assert.Equal("8", other.GetProperty("quantity").GetString());
            Assert.Contains("in state Defective", refused.GetProperty("title").GetString(), StringComparison.Ordinal);
        }

        Assert.Equal(["Defective|2", "New|8"], await PartsAsync(main, product));
        Assert.Equal(10m, await _company.StockAsync(main, product));
    }

    [Fact]
    public async Task A_short_New_follows_the_company_setting_and_names_what_the_other_states_hold()
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var defective = await StateAsync("Defective");
        await SwitchOnAsync();
        await _company.ReceiveAsync(main, product, 10m, 10.00m);
        await SplitAsync(main, product, newQuantity: 1m, defective, quantity: 9m);

        // The total would cover it; New does not, and another state is never taken in its place.
        var refused = await RefusedAsync(Issues, Take(main, (product, "2", null)), "inventory.insufficient_stock");
        Assert.Equal("1", refused.GetProperty("available").GetString());
        Assert.Equal(JsonValueKind.Null, refused.GetProperty("stateId").ValueKind);
        Assert.Contains("Also in stock: Defective 9.", refused.GetProperty("title").GetString(), StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.OK, (await _company.PutJsonAsync("/api/inventory/settings", new { allowNegativeStock = true })).StatusCode);
        await PostedAsync(Issues, Take(main, (product, "2", null)));
        Assert.Equal(["Defective|9", "New|-1"], await PartsAsync(main, product));
    }

    [Fact]
    public async Task A_sale_dated_earlier_that_New_does_not_cover_names_the_state()
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var defective = await StateAsync("Defective");
        await SwitchOnAsync();
        await _company.ReceiveAsync(main, product, 10m, 10.00m);
        await SplitAsync(main, product, newQuantity: 1m, defective, quantity: 9m);
        var customer = await _company.CreateCustomerAsync();
        var invoice = await _company.DraftAsync(customer, main, product, 2m, 20.00m, issueDate: _company.TodayPlus(-3));

        var response = await _company.PostAsync(invoice);

        var answer = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Conflict, answer);
        var refused = JsonDocument.Parse(answer).RootElement;
        Assert.Equal("inventory.short_on_date", refused.GetProperty("code").GetString());
        Assert.Equal("New", refused.GetProperty("state").GetString());
        Assert.True(refused.GetProperty("newState").GetBoolean());
        Assert.Equal("1", refused.GetProperty("available").GetString());
    }

    [Fact]
    public async Task Parallel_issues_of_the_last_of_a_state_let_one_through()
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var defective = await StateAsync("Defective");
        await SwitchOnAsync();
        await _company.ReceiveAsync(main, product, 9m, 10.00m);
        await SplitAsync(main, product, newQuantity: 8m, defective, quantity: 1m);

        var issues = await Task.WhenAll(
            _company.PostJsonAsync(Issues, Take(main, (product, "1", defective))),
            _company.PostJsonAsync(Issues, Take(main, (product, "1", defective))));

        Assert.Single(issues, issue => issue.StatusCode == HttpStatusCode.Created);
        Assert.Single(issues, issue => issue.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(["Defective|0", "New|8"], await PartsAsync(main, product));
    }

    [Fact]
    public async Task New_s_own_id_is_New_and_changes_the_one_New_part()
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var defective = await StateAsync("Defective");
        await SwitchOnAsync();
        await _company.ReceiveAsync(main, product, 10m, 10.00m);
        await SplitAsync(main, product, newQuantity: 8m, defective, quantity: 2m);

        var byId = await PostedAsync(Issues, Take(main, (product, "1", Tenant)));
        await PostedAsync(Issues, Take(main, (product, "1", null)));
        await PostedAsync(Receipts, new { warehouseId = main, lines = new[] { new { productId = product, quantity = "1", unitCost = "10", stateId = Tenant } } });

        Assert.DoesNotContain("stateId", byId.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(["Defective|2", "New|7"], await PartsAsync(main, product));
        Assert.Empty(await OwnerRowsAsync($"SELECT id::text FROM inventory.stock_movements WHERE tenant_id = '{Tenant}' AND state_id IS NOT NULL"));
    }

    [Fact]
    public async Task A_state_that_is_not_the_company_s_or_not_allowed_on_the_posting_is_refused()
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var defective = await StateAsync("Defective");
        await using var other = SalesHarness.OnHost(_harness, "parts-other");
        await other.InitializeAsync();
        var theirs = await StateAsync(other, "Theirs");
        await _company.ReceiveAsync(main, product, 10m, 10.00m);

        // Off: no state is named on a line, New's own id included.
        foreach (var state in (Guid[])[defective, Tenant])
        {
            var off = await RefusedAsync(Issues, Take(main, (product, "1", state)), "inventory.states_off", HttpStatusCode.Conflict);
            Assert.True(off.GetProperty("errors").TryGetProperty("/lines/0/stateId", out _), off.GetRawText());
        }

        await SwitchOnAsync();
        foreach (var state in (Guid[])[theirs, Guid.CreateVersion7()])
        {
            await RefusedAsync(Issues, Take(main, (product, "1", state)), "inventory.state_not_found", HttpStatusCode.NotFound);
        }

        await RefusedAsync(
            Receipts,
            new { warehouseId = main, lines = new[] { new { productId = product, quantity = "1", unitCost = "10", stateId = defective } } },
            "inventory.posting_invalid",
            HttpStatusCode.BadRequest);

        Assert.Equal(10m, await _company.StockAsync(main, product));
    }

    [Fact]
    public async Task The_stock_contract_takes_no_state_change()
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        await _company.ReceiveAsync(main, product, 10m, 10.00m);
        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        var tenantContext = scope.ServiceProvider.GetRequiredService<TenantContext>();
        tenantContext.Current = _company.Tenant;
        tenantContext.UserId = Guid.CreateVersion7();

        var refused = await scope.ServiceProvider.GetRequiredService<IStockService>().PostAsync(
            new StockPosting("state_change", main, null, [new StockPostingLine(product, 1m, null)], null),
            transaction: null,
            Ct);

        Assert.Equal("inventory.posting_invalid", refused.Error?.Code);
        Assert.Equal(10m, await _company.StockAsync(main, product));
    }

    [Fact]
    public async Task A_state_that_holds_stock_cannot_be_deactivated()
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var defective = await StateAsync("Defective");
        await SwitchOnAsync();
        await _company.ReceiveAsync(main, product, 10m, 10.00m);
        await SplitAsync(main, product, newQuantity: 8m, defective, quantity: 2m);
        var deactivate = new { name = "Defective", canBeSold = true, isActive = false };

        var refused = await _company.PutJsonAsync($"/api/inventory/states/{defective}", deactivate);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("inventory.state_in_use", await SalesHarness.CodeOf(refused));

        // Its part is back at 0: the row stays and blocks nothing.
        await PostedAsync(Issues, Take(main, (product, "2", defective)));
        Assert.Equal(HttpStatusCode.OK, (await _company.PutJsonAsync($"/api/inventory/states/{defective}", deactivate)).StatusCode);
    }

    [Fact]
    public async Task With_the_switch_off_again_the_other_states_stay_apart()
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var defective = await StateAsync("Defective");
        await SwitchOnAsync();
        await _company.ReceiveAsync(main, product, 10m, 10.00m);
        await SplitAsync(main, product, newQuantity: 8m, defective, quantity: 2m);
        await OwnerExecuteAsync($"UPDATE inventory.settings SET use_states = false WHERE tenant_id = '{Tenant}'");

        await _company.ReceiveAsync(main, product, 1m, 10.00m);
        var refused = await RefusedAsync(Issues, Take(main, (product, "10", null)), "inventory.insufficient_stock");

        Assert.Equal("9", refused.GetProperty("available").GetString());
        Assert.Contains("Also in stock: Defective 2.", refused.GetProperty("title").GetString(), StringComparison.Ordinal);
        Assert.Equal(["Defective|2", "New|9"], await PartsAsync(main, product));
    }

    [Fact]
    public async Task Another_company_can_neither_read_nor_write_the_parts()
    {
        var main = await _company.CreateWarehouseAsync();
        var product = await _company.CreateProductAsync();
        var defective = await StateAsync("Defective");
        await _company.ReceiveAsync(main, product, 10m, 10.00m);
        await SplitAsync(main, product, newQuantity: 8m, defective, quantity: 2m);
        await using var other = SalesHarness.OnHost(_harness, "parts-rls");
        await other.InitializeAsync();

        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, other.Tenant, Ct);

        Assert.Equal(0, await TestDatabase.CountAsync(app, $"SELECT count(*) FROM inventory.stock_balance_parts WHERE warehouse_id = '{main}'", Ct));
        Assert.Equal(0, await TestDatabase.ExecuteAsync(app, $"UPDATE inventory.stock_balance_parts SET quantity = 0 WHERE warehouse_id = '{main}'", Ct));
        var planted = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(app, InsertPart(Tenant, main, product, Guid.CreateVersion7(), 5m), Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, planted.SqlState);
        Assert.Contains("row-level security", planted.MessageText, StringComparison.Ordinal);
        var deleted = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(app, "DELETE FROM inventory.stock_balance_parts", Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, deleted.SqlState);
        Assert.Equal(["Defective|2", "New|8"], await PartsAsync(main, product));
    }

    private static object Receipt(Guid warehouse, Guid product, string quantity, string unitCost) =>
        new { warehouseId = warehouse, lines = new[] { new { productId = product, quantity, unitCost } } };

    private static object Take(Guid warehouse, params (Guid Product, string Quantity, Guid? State)[] lines) =>
        new { warehouseId = warehouse, lines = lines.Select(line => new { productId = line.Product, quantity = line.Quantity, stateId = line.State }).ToArray() };

    private static object Transfer(Guid warehouse, Guid target, params (Guid Product, string Quantity, Guid? State)[] lines) =>
        new
        {
            warehouseId = warehouse,
            targetWarehouseId = target,
            lines = lines.Select(line => new { productId = line.Product, quantity = line.Quantity, stateId = line.State }).ToArray(),
        };

    private async Task<JsonElement> PostedAsync(string path, object body)
    {
        var response = await _company.PostJsonAsync(path, body);
        var answer = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{path}: {(int)response.StatusCode} {answer}");
        return JsonDocument.Parse(answer).RootElement.Clone();
    }

    private async Task<JsonElement> RefusedAsync(string path, object body, string code, HttpStatusCode status = HttpStatusCode.Conflict)
    {
        var response = await _company.PostJsonAsync(path, body);
        var answer = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == status, $"{path}: {(int)response.StatusCode} {answer}");
        var problem = JsonDocument.Parse(answer).RootElement.Clone();
        Assert.Equal(code, problem.GetProperty("code").GetString());
        return problem;
    }

    private async Task<JsonElement> ReadAsync(string path) => await _company.Client.GetFromJsonAsync<JsonElement>(path, Ct);

    private Task<JsonElement> DocumentAsync(JsonElement posted) =>
        ReadAsync($"/api/inventory/documents/{posted.GetProperty("documentId").GetGuid()}");

    private Task<JsonElement> MovementsAsync(Guid product) => ReadAsync($"/api/inventory/movements?productId={product}");

    private async Task<JsonElement> ReconciliationAsync() => (await ReadAsync("/api/reporting/stock")).GetProperty("reconciliation");

    private async Task CountAsync(Guid warehouse, Guid product, string counted)
    {
        var draft = await PostedAsync("/api/inventory/counts", new { warehouseId = warehouse, lines = new[] { new { productId = product, countedQuantity = counted } } });
        var posted = await _company.PostJsonAsync($"/api/inventory/counts/{draft.GetProperty("id").GetGuid()}/post", new { });
        Assert.True(posted.StatusCode == HttpStatusCode.OK, await posted.Content.ReadAsStringAsync(Ct));
    }

    private async Task<Guid> SellAsync(Guid warehouse, Guid product, decimal quantity)
    {
        var customer = await _company.CreateCustomerAsync();
        // Dated today: the goods may have been counted today, and a count refuses a sale dated before it (GH #889).
        var invoice = await _company.DraftAsync(customer, warehouse, product, quantity, 20.00m, issueDate: _company.Today);
        await _company.PostAndReadAsync(invoice);
        return invoice;
    }

    private async Task CreditAsync(Guid invoice, string quantity)
    {
        var line = (await ReadAsync($"/api/sales/invoices/{invoice}")).GetProperty("lines").EnumerateArray().Single().GetProperty("id").GetGuid();
        var note = await PostedAsync(
            $"/api/sales/invoices/{invoice}/credit-notes",
            new { issueDate = _company.Today, lines = new[] { new { invoiceLineId = line, quantity } } });
        await _company.PostAndReadAsync(note.GetProperty("id").GetGuid());
    }

    private async Task<Guid> OpenAsync(Guid warehouse, Guid product) =>
        (await PostedAsync(Opening, new { warehouseId = warehouse, asOf = _company.Today, lines = new[] { new { productId = product, quantity = "10", unitCost = "10" } } }))
            .GetProperty("documentId").GetGuid();

    private Task<Guid> StateAsync(string name) => StateAsync(_company, name);

    private static async Task<Guid> StateAsync(SalesHarness company, string name)
    {
        var created = await company.PostJsonAsync("/api/inventory/states", new { name, canBeSold = true, isActive = true });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    /// <summary>What PR S4's route will set.</summary>
    private Task SwitchOnAsync() =>
        OwnerExecuteAsync(
            "INSERT INTO inventory.settings (id, tenant_id, allow_negative_stock, use_states) "
            + $"VALUES ('{Guid.CreateVersion7()}', '{Tenant}', false, true) ON CONFLICT (tenant_id) DO UPDATE SET use_states = true");

    /// <summary>What PR S3's state change will write: part of a balance becomes another state, and the rest of it is New.</summary>
    private async Task SplitAsync(Guid warehouse, Guid product, decimal newQuantity, Guid state, decimal quantity)
    {
        await OwnerExecuteAsync(InsertPart(Tenant, warehouse, product, Tenant, newQuantity));
        await OwnerExecuteAsync(InsertPart(Tenant, warehouse, product, state, quantity));
    }

    private static string InsertPart(Guid tenant, Guid warehouse, Guid product, Guid state, decimal quantity) =>
        "INSERT INTO inventory.stock_balance_parts (id, tenant_id, warehouse_id, product_id, state_id, quantity) "
        + $"VALUES ('{Guid.CreateVersion7()}', '{tenant}', '{warehouse}', '{product}', '{state}', {SalesHarness.Text(quantity)})";

    /// <summary>The parts of one balance as "state|quantity", ordered by the state's name.</summary>
    private Task<List<string>> PartsAsync(Guid warehouse, Guid product) =>
        OwnerRowsAsync(
            $"""
            SELECT CASE WHEN part.state_id = part.tenant_id THEN 'New' ELSE state.name END || '|' || trim_scale(part.quantity)::text
              FROM inventory.stock_balance_parts AS part
              LEFT JOIN inventory.stock_states AS state ON state.id = part.state_id
             WHERE part.tenant_id = '{Tenant}' AND part.warehouse_id = '{warehouse}' AND part.product_id = '{product}'
             ORDER BY 1
            """);

    private async Task<List<string>> OwnerRowsAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.StringsAsync(owner, sql, Ct);
    }

    private async Task OwnerExecuteAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, sql, Ct);
    }
}
