using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using Npgsql;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// The employee on a sales invoice and on a stock document or count (decision 47, plan employee-on-document rev 3, E2). The server
/// settles the employee at posting: none sent means the signed-in user's own record, one sent must be of this company and active. The
/// name is copied at posting and kept; a posted stock document and a posted count refuse a change of either column (a posted invoice is
/// already frozen whole by <c>sales.guard_invoice</c>).
/// </summary>
public sealed class EmployeeOnDocumentTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private const string Employees = "/api/identity/employees";

    private BffHarness _harness = null!;

    private SalesHarness _company = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = await host.EnsureStartedAsync(postgres);
        _company = SalesHarness.OnHost(_harness, "emp");
        await _company.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task A_receipt_without_an_employee_takes_the_signed_in_users_own()
    {
        var (warehouse, product) = await ReadyAsync();

        var posted = await PostedAsync(await ReceiptAsync(warehouse, product));

        var own = Assert.Single(await RowsAsync($"SELECT id::text || '|' || name FROM identity.employees WHERE tenant_id = '{_company.Tenant.Value}' AND user_id IS NOT NULL"));
        Assert.Equal(own, $"{posted.GetProperty("employeeId").GetGuid()}|{posted.GetProperty("employeeName").GetString()}");
        var document = posted.GetProperty("documentId").GetGuid();
        Assert.Equal(
            [own],
            await RowsAsync($"SELECT employee_id::text || '|' || employee_name FROM inventory.stock_documents WHERE id = '{document}'"));
    }

    [Fact]
    public async Task A_chosen_employee_is_stamped_and_a_rename_leaves_the_stored_name()
    {
        var (warehouse, product) = await ReadyAsync();
        var aysel = await CreateEmployeeAsync(_company.Client, "Aysel");

        var posted = await PostedAsync(await ReceiptAsync(warehouse, product, aysel));
        Assert.Equal(aysel, posted.GetProperty("employeeId").GetGuid());
        Assert.Equal("Aysel", posted.GetProperty("employeeName").GetString());

        var renamed = await _company.PutJsonAsync($"{Employees}/{aysel}", new { name = "Aysel M.", isActive = true });
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);

        var document = await _company.Client.GetFromJsonAsync<JsonElement>($"/api/inventory/documents/{posted.GetProperty("documentId").GetGuid()}", Ct);
        Assert.Equal("Aysel", document.GetProperty("employeeName").GetString());
        Assert.Equal(aysel, document.GetProperty("employeeId").GetGuid());
    }

    [Fact]
    public async Task Another_companys_employee_is_refused_and_nothing_is_posted()
    {
        var (warehouse, product) = await ReadyAsync();
        await using var other = SalesHarness.OnHost(_harness, "emp-other");
        await other.InitializeAsync();
        var theirs = await CreateEmployeeAsync(other.Client, "Rauf");

        var refused = await ReceiptAsync(warehouse, product, theirs);

        await AssertRefusedAsync(refused, HttpStatusCode.BadRequest, "identity.employee_unknown");
        Assert.Equal(0m, await _company.StockAsync(warehouse, product));
    }

    [Fact]
    public async Task An_inactive_employee_is_refused_at_posting_but_a_repeated_post_answers_as_before()
    {
        var (warehouse, product) = await ReadyAsync();
        var aysel = await CreateEmployeeAsync(_company.Client, "Aysel");
        var key = Guid.NewGuid().ToString();
        var first = await PostedAsync(await ReceiptAsync(warehouse, product, aysel, key));

        Assert.Equal(HttpStatusCode.OK, (await _company.PutJsonAsync($"{Employees}/{aysel}", new { name = "Aysel", isActive = false })).StatusCode);

        var again = await PostedAsync(await ReceiptAsync(warehouse, product, aysel, key));
        Assert.Equal(first.GetProperty("documentId").GetGuid(), again.GetProperty("documentId").GetGuid());
        Assert.Equal(first.GetProperty("number").GetString(), again.GetProperty("number").GetString());

        var fresh = await ReceiptAsync(warehouse, product, aysel);
        await AssertRefusedAsync(fresh, HttpStatusCode.Conflict, "identity.employee_inactive");
        Assert.Equal(1m, await _company.StockAsync(warehouse, product));
    }

    [Fact]
    public async Task An_inactive_own_record_is_refused()
    {
        var (warehouse, product) = await ReadyAsync();
        await PostedAsync(await ReceiptAsync(warehouse, product));
        var row = Assert.Single(await RowsAsync($"SELECT id::text || '|' || user_id::text FROM identity.employees WHERE tenant_id = '{_company.Tenant.Value}' AND user_id IS NOT NULL")).Split('|');

        // A change replaces the record, so the link to the login is sent again; without it the record would be unlinked.
        var deactivated = await _company.PutJsonAsync($"{Employees}/{row[0]}", new { name = "Me", userId = Guid.Parse(row[1]), isActive = false });
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);

        var refused = await ReceiptAsync(warehouse, product);

        await AssertRefusedAsync(refused, HttpStatusCode.Conflict, "identity.employee_inactive");
    }

    [Fact]
    public async Task Two_parallel_first_posts_leave_one_own_record()
    {
        var (warehouse, product) = await ReadyAsync();

        var posts = await Task.WhenAll(ReceiptAsync(warehouse, product), ReceiptAsync(warehouse, product));

        Assert.All(posts, post => Assert.Equal(HttpStatusCode.Created, post.StatusCode));
        Assert.Equal(
            ["1"],
            await RowsAsync($"SELECT count(*)::text FROM identity.employees WHERE tenant_id = '{_company.Tenant.Value}' AND user_id IS NOT NULL"));
    }

    [Fact]
    public async Task A_count_takes_its_employee_at_posting_and_keeps_it()
    {
        var (warehouse, product) = await ReadyAsync();
        await PostedAsync(await ReceiptAsync(warehouse, product));
        var aysel = await CreateEmployeeAsync(_company.Client, "Aysel");
        var count = await DraftCountAsync(warehouse, product);

        var posted = await _company.PostJsonAsync($"/api/inventory/counts/{count}/post", new { employeeId = aysel });

        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        var body = await posted.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(aysel, body.GetProperty("employeeId").GetGuid());
        Assert.Equal("Aysel", body.GetProperty("employeeName").GetString());

        var own = await DraftCountAsync(warehouse, product);
        var byDefault = await (await _company.PostJsonAsync($"/api/inventory/counts/{own}/post", new { })).Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.NotEqual(aysel, byDefault.GetProperty("employeeId").GetGuid());
        Assert.False(string.IsNullOrWhiteSpace(byDefault.GetProperty("employeeName").GetString()));
    }

    [Fact]
    public async Task A_count_refuses_another_companys_employee_and_stays_a_draft()
    {
        var (warehouse, product) = await ReadyAsync();
        await PostedAsync(await ReceiptAsync(warehouse, product));
        await using var other = SalesHarness.OnHost(_harness, "emp-other2");
        await other.InitializeAsync();
        var theirs = await CreateEmployeeAsync(other.Client, "Rauf");
        var count = await DraftCountAsync(warehouse, product);

        var refused = await _company.PostJsonAsync($"/api/inventory/counts/{count}/post", new { employeeId = theirs });

        await AssertRefusedAsync(refused, HttpStatusCode.BadRequest, "identity.employee_unknown");
        Assert.Equal(["draft"], await RowsAsync($"SELECT status FROM inventory.stock_counts WHERE id = '{count}'"));
    }

    [Theory]
    [InlineData("employee_id", "gen_random_uuid()")]
    [InlineData("employee_name", "'Someone else'")]
    public async Task A_posted_stock_document_refuses_a_change_of_its_employee(string column, string value)
    {
        var (warehouse, product) = await ReadyAsync();
        var posted = await PostedAsync(await ReceiptAsync(warehouse, product));
        var document = posted.GetProperty("documentId").GetGuid();

        var refused = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var owner = await OwnerAsync();
            await TestDatabase.ExecuteAsync(owner, $"UPDATE inventory.stock_documents SET {column} = {value} WHERE id = '{document}'", Ct);
        });

        Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
        Assert.Contains("employee", refused.MessageText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("employee_id", "gen_random_uuid()")]
    [InlineData("employee_name", "'Someone else'")]
    public async Task A_posted_count_refuses_a_change_of_its_employee(string column, string value)
    {
        var (warehouse, product) = await ReadyAsync();
        await PostedAsync(await ReceiptAsync(warehouse, product));
        var count = await DraftCountAsync(warehouse, product);
        Assert.Equal(HttpStatusCode.OK, (await _company.PostJsonAsync($"/api/inventory/counts/{count}/post", new { })).StatusCode);

        var refused = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var owner = await OwnerAsync();
            await TestDatabase.ExecuteAsync(owner, $"UPDATE inventory.stock_counts SET {column} = {value} WHERE id = '{count}'", Ct);
        });

        Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
        Assert.Contains("employee", refused.MessageText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_invoice_takes_the_chosen_employee_or_the_users_own_and_refuses_a_stranger()
    {
        var (warehouse, product) = await ReadyAsync();
        await _company.ReceiveAsync(warehouse, product, 10m, 1m);
        var customer = await _company.CreateCustomerAsync();
        var aysel = await CreateEmployeeAsync(_company.Client, "Aysel");
        await using var other = SalesHarness.OnHost(_harness, "emp-other3");
        await other.InitializeAsync();
        var theirs = await CreateEmployeeAsync(other.Client, "Rauf");

        var chosenDraft = await _company.DraftAsync(customer, warehouse, product, 1m, 5m);
        var stranger = await BffHarness.PostJsonAsync(_company.Client, $"/api/sales/invoices/{chosenDraft}/post", new { employeeId = theirs });
        await AssertRefusedAsync(stranger, HttpStatusCode.BadRequest, "identity.employee_unknown");
        Assert.Equal(["draft"], await RowsAsync($"SELECT status FROM sales.invoices WHERE id = '{chosenDraft}'"));

        var chosen = await BffHarness.PostJsonAsync(_company.Client, $"/api/sales/invoices/{chosenDraft}/post", new { employeeId = aysel });
        Assert.Equal(HttpStatusCode.OK, chosen.StatusCode);
        var chosenBody = await chosen.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(aysel, chosenBody.GetProperty("employeeId").GetGuid());
        Assert.Equal("Aysel", chosenBody.GetProperty("employeeName").GetString());

        var ownDraft = await _company.DraftAsync(customer, warehouse, product, 1m, 5m);
        var own = await _company.PostAndReadAsync(ownDraft);
        Assert.NotEqual(aysel, own.GetProperty("employeeId").GetGuid());
        Assert.False(string.IsNullOrWhiteSpace(own.GetProperty("employeeName").GetString()));

        var inactiveDraft = await _company.DraftAsync(customer, warehouse, product, 1m, 5m);
        Assert.Equal(HttpStatusCode.OK, (await _company.PutJsonAsync($"{Employees}/{aysel}", new { name = "Aysel", isActive = false })).StatusCode);
        var inactive = await BffHarness.PostJsonAsync(_company.Client, $"/api/sales/invoices/{inactiveDraft}/post", new { employeeId = aysel });
        await AssertRefusedAsync(inactive, HttpStatusCode.Conflict, "identity.employee_inactive");
    }

    private async Task<(Guid Warehouse, Guid Product)> ReadyAsync() =>
        (await _company.CreateWarehouseAsync(), await _company.CreateProductAsync());

    private Task<HttpResponseMessage> ReceiptAsync(Guid warehouse, Guid product, Guid? employee = null, string? key = null)
    {
        var body = new
        {
            warehouseId = warehouse,
            employeeId = employee,
            lines = new[] { new { productId = product, quantity = "1", unitCost = "10" } },
        };
        return key is null
            ? _company.PostJsonAsync("/api/inventory/receipts", body)
            : BffHarness.PostJsonAsync(_company.Client, "/api/inventory/receipts", body, new Dictionary<string, string> { ["Idempotency-Key"] = key });
    }

    private async Task<Guid> DraftCountAsync(Guid warehouse, Guid product)
    {
        var created = await _company.PostJsonAsync(
            "/api/inventory/counts",
            new
            {
                warehouseId = warehouse,
                lines = new[] { new { productId = product, countedQuantity = 7m.ToString(CultureInfo.InvariantCulture) } },
            });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static async Task<Guid> CreateEmployeeAsync(HttpClient browser, string name)
    {
        var response = await BffHarness.PostJsonAsync(browser, Employees, new { name });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> PostedAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode} {body}");
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static async Task AssertRefusedAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
    }

    private async Task<List<string>> RowsAsync(string sql)
    {
        await using var owner = await OwnerAsync();
        return await TestDatabase.StringsAsync(owner, sql, Ct);
    }

    private Task<NpgsqlConnection> OwnerAsync() => TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
}
