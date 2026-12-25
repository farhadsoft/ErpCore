using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using Npgsql;

namespace ErpCore.IntegrationTests.Inventory;

/// <summary>
/// The company's list of goods states (plan 58, part A, PR S1; tests 12 and 13 for this list): the built-in New, the states a company
/// adds, what is refused, that one company can neither read nor write another's, and that a change is on record. A state has no effect
/// on any stock yet.
/// </summary>
public sealed class StockStateTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<SharedHost>, IClassFixture<PostgresFixture>
{
    private const string States = "/api/inventory/states";

    private BffHarness _harness = null!;

    private SalesHarness _company = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = await host.EnsureStartedAsync(postgres);
        _company = SalesHarness.OnHost(_harness, "states");
        await _company.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task A_new_company_lists_only_the_built_in_New_and_reading_writes_no_row()
    {
        var listed = Assert.Single(await ListAsync(_company.Client));

        Assert.Equal(_company.Tenant.Value, listed.GetProperty("id").GetGuid());
        Assert.Equal("New", listed.GetProperty("name").GetString());
        Assert.True(listed.GetProperty("canBeSold").GetBoolean());
        Assert.True(listed.GetProperty("isActive").GetBoolean());
        Assert.True(listed.GetProperty("isNew").GetBoolean());
        Assert.Empty(await RowsAsync());
    }

    [Fact]
    public async Task An_added_state_is_listed_after_New_changed_and_deactivated_and_each_change_is_on_record()
    {
        var used = await CreateAsync(_company.Client, "Used", canBeSold: true);
        var defective = await CreateAsync(_company.Client, "  Defective  ", canBeSold: false);
        Assert.Equal(["New", "Defective", "Used"], await NamesAsync(_company.Client));

        var changed = await _company.PutJsonAsync($"{States}/{defective}", new { name = "Damaged", canBeSold = true, isActive = false });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var view = await changed.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("Damaged", view.GetProperty("name").GetString());
        Assert.True(view.GetProperty("canBeSold").GetBoolean());
        Assert.False(view.GetProperty("isActive").GetBoolean());
        Assert.False(view.GetProperty("isNew").GetBoolean());

        // The same body again changes nothing, so it adds nothing to the record.
        Assert.Equal(HttpStatusCode.OK, (await _company.PutJsonAsync($"{States}/{defective}", new { name = "Damaged", canBeSold = true, isActive = false })).StatusCode);

        // A deactivated state stays in the list: an old line may still name it.
        Assert.Equal(["New", "Damaged", "Used"], await NamesAsync(_company.Client));
        Assert.NotEqual(used, defective);

        // The harness clock is frozen, so both rows carry the same occurred_at; the id (UUIDv7) says which came first.
        var record = await OwnerRowsAsync(
            $"SELECT action || ' ' || changes::text FROM audit.entries WHERE tenant_id = '{_company.Tenant.Value}' AND entity_type = 'StockState' AND entity_id LIKE '%{defective}%' ORDER BY occurred_at, id");
        Assert.Equal(2, record.Count);
        Assert.StartsWith("Created", record[0], StringComparison.Ordinal);
        Assert.Contains("Defective", record[0], StringComparison.Ordinal);
        Assert.StartsWith("Updated", record[1], StringComparison.Ordinal);
        Assert.All(["Damaged", "Defective", "Name", "CanBeSold", "IsActive"], word => Assert.Contains(word, record[1], StringComparison.Ordinal));
    }

    [Fact]
    public async Task New_cannot_be_changed_and_no_state_may_take_its_name()
    {
        var builtIn = _company.Tenant.Value;
        await AssertRefusedAsync(
            await _company.PutJsonAsync($"{States}/{builtIn}", new { name = "New", canBeSold = false, isActive = true }),
            HttpStatusCode.Conflict,
            "inventory.state_new_fixed");

        await AssertRefusedAsync(await PostAsync(_company.Client, "new"), HttpStatusCode.Conflict, "inventory.state_name_taken");
        var used = await CreateAsync(_company.Client, "Used", canBeSold: true);
        await AssertRefusedAsync(
            await _company.PutJsonAsync($"{States}/{used}", new { name = " NEW ", canBeSold = true, isActive = true }),
            HttpStatusCode.Conflict,
            "inventory.state_name_taken");

        Assert.Equal(["New", "Used"], await NamesAsync(_company.Client));
    }

    [Fact]
    public async Task New_s_name_in_the_other_languages_is_taken_too()
    {
        var used = await CreateAsync(_company.Client, "Used", canBeSold: true);

        foreach (var name in (string[])["yeni", "YENİ", "НОВИЙ", "Новий", "Nowy", "neu"])
        {
            await AssertRefusedAsync(await PostAsync(_company.Client, name), HttpStatusCode.Conflict, "inventory.state_name_taken");
            await AssertRefusedAsync(
                await _company.PutJsonAsync($"{States}/{used}", new { name, canBeSold = true, isActive = true }),
                HttpStatusCode.Conflict,
                "inventory.state_name_taken");
        }

        Assert.Equal(["New", "Used"], await NamesAsync(_company.Client));
    }

    [Fact]
    public async Task A_name_is_taken_once_whatever_its_case_on_create_and_on_change()
    {
        await CreateAsync(_company.Client, "Defective", canBeSold: false);
        var used = await CreateAsync(_company.Client, "Used", canBeSold: true);

        await AssertRefusedAsync(await PostAsync(_company.Client, " defective"), HttpStatusCode.Conflict, "inventory.state_name_taken");
        await AssertRefusedAsync(
            await _company.PutJsonAsync($"{States}/{used}", new { name = "DEFECTIVE", canBeSold = true, isActive = true }),
            HttpStatusCode.Conflict,
            "inventory.state_name_taken");

        // The Azerbaijani capital İ is i in another case.
        await CreateAsync(_company.Client, "İkinci əl", canBeSold: true);
        await AssertRefusedAsync(await PostAsync(_company.Client, "ikinci əl"), HttpStatusCode.Conflict, "inventory.state_name_taken");

        Assert.Equal(["New", "Defective", "İkinci əl", "Used"], await NamesAsync(_company.Client));
    }

    [Theory]
    [InlineData("""{"canBeSold":true,"isActive":true}""")]
    [InlineData("""{"name":"   ","canBeSold":true,"isActive":true}""")]
    [InlineData("""{"name":"Used","isActive":true}""")]
    [InlineData("""{"name":"Used","canBeSold":true}""")]
    [InlineData("""{"name":"Us\u0000ed","canBeSold":true,"isActive":true}""")]
    [InlineData("""{"name":"Us\ned","canBeSold":true,"isActive":true}""")]
    [InlineData("""{"name":"\u202EdesU","canBeSold":true,"isActive":true}""")]
    [InlineData("""{"name":"Us\u200Bed","canBeSold":true,"isActive":true}""")]
    [InlineData("""{"name":"Us\u2028ed","canBeSold":true,"isActive":true}""")]
    [InlineData("""{"name":"Us\uD800ed","canBeSold":true,"isActive":true}""")]
    [InlineData("""{"name":"Us\uFFFEed","canBeSold":true,"isActive":true}""")]
    [InlineData("""{"name":"01234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890","canBeSold":true,"isActive":true}""")]
    public async Task A_bad_body_is_a_400_and_adds_nothing(string body)
    {
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var request = new HttpRequestMessage(HttpMethod.Post, States) { Content = content };
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(_company.Client));

        var refused = await _company.Client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Empty(await RowsAsync());
    }

    [Fact]
    public async Task A_name_of_100_characters_is_taken()
    {
        await CreateAsync(_company.Client, new string('a', 100), canBeSold: true);

        Assert.Equal(2, (await ListAsync(_company.Client)).Count);
    }

    [Fact]
    public async Task Another_company_can_neither_read_nor_write_the_states_and_may_use_the_same_name()
    {
        var mine = await CreateAsync(_company.Client, "Defective", canBeSold: false);
        await using var other = SalesHarness.OnHost(_harness, "states-other");
        await other.InitializeAsync();

        Assert.Equal(["New"], await NamesAsync(other.Client));
        await AssertRefusedAsync(
            await other.PutJsonAsync($"{States}/{mine}", new { name = "Theirs", canBeSold = true, isActive = true }),
            HttpStatusCode.NotFound,
            "inventory.state_not_found");
        await CreateAsync(other.Client, "Defective", canBeSold: true);
        Assert.Equal(["New", "Defective"], await NamesAsync(_company.Client));

        // Under the application's own database login, whatever the query asks for.
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, other.Tenant, Ct);
        Assert.Equal(0, await TestDatabase.CountAsync(app, $"SELECT count(*) FROM inventory.stock_states WHERE id = '{mine}'", Ct));
        Assert.Equal(0, await TestDatabase.ExecuteAsync(app, $"UPDATE inventory.stock_states SET name = 'Theirs' WHERE id = '{mine}'", Ct));
        var insert = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(app, Insert(Guid.CreateVersion7(), _company.Tenant.Value, "Planted", sold: true), Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, insert.SqlState);
        Assert.Contains("row-level security", insert.MessageText, StringComparison.Ordinal);
    }

    /// <summary>What switching states on will write (PR S2): New's own row. The database keeps it sellable and lets nobody delete a state.</summary>
    [Fact]
    public async Task The_database_keeps_New_sellable_and_refuses_a_delete()
    {
        var tenant = _company.Tenant.Value;
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _company.Tenant, Ct);

        var unsellable = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(app, Insert(tenant, tenant, "New", sold: false), Ct));
        Assert.Equal(PostgresErrorCodes.CheckViolation, unsellable.SqlState);
        Assert.Equal(1, await TestDatabase.ExecuteAsync(app, Insert(tenant, tenant, "New", sold: true), Ct));
        var renamed = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(app, $"UPDATE inventory.stock_states SET normalized_name = 'OLD' WHERE id = '{tenant}'", Ct));
        Assert.Equal(PostgresErrorCodes.CheckViolation, renamed.SqlState);
        var deleted = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(app, "DELETE FROM inventory.stock_states", Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, deleted.SqlState);

        // The row changes nothing on screen: New is still listed once, first.
        Assert.Equal(["New"], await NamesAsync(_company.Client));
    }

    private static string Insert(Guid id, Guid tenant, string name, bool sold) =>
        "INSERT INTO inventory.stock_states (id, tenant_id, name, normalized_name, can_be_sold, is_active, version, created_at, updated_at) "
        + $"VALUES ('{id}', '{tenant}', '{name}', '{name.ToUpperInvariant()}', {(sold ? "true" : "false")}, true, 1, now(), now())";

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string name, bool canBeSold = true) =>
        BffHarness.PostJsonAsync(client, States, new { name, canBeSold, isActive = true });

    private static async Task<Guid> CreateAsync(HttpClient client, string name, bool canBeSold)
    {
        var created = await PostAsync(client, name, canBeSold);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var view = await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(name.Trim(), view.GetProperty("name").GetString());
        Assert.Equal(canBeSold, view.GetProperty("canBeSold").GetBoolean());
        return view.GetProperty("id").GetGuid();
    }

    private static async Task<List<JsonElement>> ListAsync(HttpClient client) =>
        [.. (await client.GetFromJsonAsync<JsonElement>(States, Ct)).EnumerateArray()];

    private static async Task<List<string?>> NamesAsync(HttpClient client) =>
        [.. (await ListAsync(client)).Select(state => state.GetProperty("name").GetString())];

    private static async Task AssertRefusedAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(code, problem.GetProperty("code").GetString());
    }

    private Task<List<string>> RowsAsync() =>
        OwnerRowsAsync($"SELECT name FROM inventory.stock_states WHERE tenant_id = '{_company.Tenant.Value}'");

    private async Task<List<string>> OwnerRowsAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.StringsAsync(owner, sql, Ct);
    }
}
