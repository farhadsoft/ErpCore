using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.SharedKernel;

namespace ErpCore.IntegrationTests.Parties;

/// <summary>
/// The narrower right "add a customer" (ERPCO-787): a cashier adds a new customer and nothing else. The credit limit and the group
/// stay with the roles that write parties, and a tax ID that already exists says who it is and who can do the rest.
/// </summary>
public sealed class AddCustomerRightTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Customers = "/api/metadata/records/customer";

    private const string Who = "A member with the role Sales, Shop manager, Accountant or Admin";

    private BffHarness _harness = null!;
    private HttpClient _cashier = null!;
    private TenantId _tenant;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"add-customer-{Guid.NewGuid():N}@example.com";
        _tenant = await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);

        var cashier = $"cashier-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(cashier, ["Cashier"])).StatusCode);
        await _harness.AcceptInvitationAsync(cashier);
        _cashier = _harness.NewBrowser();
        await BffHarness.LoginAsync(_cashier, cashier);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_cashier_adds_a_customer_with_its_tax_id_contacts_and_the_companys_own_fields()
    {
        var patch = new[] { new { op = "add", path = "/customFields/-", value = new { name = "x_card", type = "string", label = new { en = "Card" } } } };
        var overlay = await _harness.PostJsonAsync("/api/metadata/entities/customer/overlay", new { baseVersion = 0, patch });
        Assert.Equal(HttpStatusCode.Created, overlay.StatusCode);

        var created = await AddAsync(Customers, new()
        {
            ["name"] = "Sefeq", ["country"] = "PL", ["taxId"] = "1111111111", ["email"] = "shop@example.com", ["phone"] = "+48 600 000 000",
            ["kind"] = "legal", ["x_card"] = "K-1",
        });

        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var saved = await _cashier.GetFromJsonAsync<JsonElement>($"{Customers}/{id}", Ct);
        Assert.Equal("Sefeq", saved.GetProperty("data").GetProperty("name").GetString());
        Assert.Equal("K-1", saved.GetProperty("data").GetProperty("x_card").GetString());
    }

    [Theory]
    [InlineData("creditLimit", "without a credit limit: leave it empty")]
    [InlineData("group", "without a group: leave it empty")]
    public async Task A_cashier_cannot_set_a_credit_limit_or_a_group(string field, string says)
    {
        var data = new Dictionary<string, object?> { ["name"] = "Acme", ["country"] = "PL" };
        data[field] = field == "group" ? await GroupAsync("Buyers") : Limit();

        var refused = await AddAsync(Customers, data);

        var problem = await ProblemAsync(refused, HttpStatusCode.BadRequest, "parties.add_only_field");
        var message = Assert.Single(problem.GetProperty("errors").GetProperty($"/{field}").EnumerateArray()).GetString()!;
        Assert.Contains(says, message, StringComparison.Ordinal);
        Assert.Contains(Who, message, StringComparison.Ordinal);
        Assert.Equal(0, await PartiesAsync());
    }

    [Fact]
    public async Task A_credit_limit_and_a_group_are_refused_together()
    {
        var group = await GroupAsync("Buyers");

        var refused = await AddAsync(Customers, new() { ["name"] = "Acme", ["country"] = "PL", ["creditLimit"] = Limit(), ["group"] = group });

        var errors = (await ProblemAsync(refused, HttpStatusCode.BadRequest, "parties.add_only_field")).GetProperty("errors");
        Assert.Equal(["/creditLimit", "/group"], errors.EnumerateObject().Select(error => error.Name).Order(StringComparer.Ordinal));
        Assert.Equal(0, await PartiesAsync());
    }

    [Fact]
    public async Task A_cashier_changes_nothing_that_exists_and_adds_no_supplier()
    {
        var id = await AdminAddsAsync(Customers, "Acme", null);
        var group = await GroupAsync("Buyers");
        var party = $"/api/parties/{id}";
        var changed = new { name = "Changed", kind = "legal", country = "PL", isActive = false };

        var refused = new Dictionary<string, HttpResponseMessage>(StringComparer.Ordinal)
        {
            ["change or archive"] = await BffHarness.PutJsonAsync(_cashier, $"{Customers}/{id}", new { version = 1, data = changed }),
            ["supplier"] = await AddAsync("/api/metadata/records/supplier", new() { ["name"] = "Vendor", ["country"] = "PL" }),
            ["role"] = await BffHarness.PostJsonAsync(_cashier, $"{party}/roles", new { role = "supplier" }),
            ["address"] = await BffHarness.PostJsonAsync(
                _cashier, $"{party}/addresses", new { kind = "billing", line1 = "Main 1", city = "Baku", country = "AZ", isPrimary = true }),
            ["contact"] = await BffHarness.PostJsonAsync(_cashier, $"{party}/contacts", new { name = "Jane" }),
            ["file template"] = await _cashier.GetAsync($"{Customers}/import/template", Ct),
            ["file load"] = await BffHarness.PostJsonAsync(_cashier, $"{Customers}/import", new { }),
            ["new group"] = await BffHarness.PostJsonAsync(_cashier, "/api/parties/groups", new { name = "Mine", parentId = (Guid?)null }),
            ["group assign"] = await BffHarness.PostJsonAsync(_cashier, "/api/parties/groups/assign", new { partyIds = new[] { id }, groupId = group }),
        };

        Assert.Equal(
            refused.Keys.Select(action => $"{action}: 403"),
            refused.Select(answer => $"{answer.Key}: {(int)answer.Value.StatusCode}"));
    }

    [Theory]
    [InlineData("customer", true, "parties.tax_id_taken_customer", "The customer \"Sefeq\" already has this tax ID: choose it")]
    [InlineData("customer", false, "parties.tax_id_taken_inactive_customer", "The customer \"Sefeq\" already has this tax ID and is not active. " + Who)]
    [InlineData("supplier", true, "parties.tax_id_taken_supplier", "The supplier \"Sefeq\" already has this tax ID. " + Who)]
    [InlineData("supplier", false, "parties.tax_id_taken_inactive_supplier", "The supplier \"Sefeq\" already has this tax ID and is not active. " + Who)]
    public async Task A_tax_id_that_exists_says_who_has_it_and_who_can_do_the_rest(string role, bool active, string code, string says)
    {
        var entity = $"/api/metadata/records/{role}";
        var id = await AdminAddsAsync(entity, "Sefeq", "1111111111");
        if (!active)
        {
            var changed = await _harness.PutJsonAsync(
                $"{entity}/{id}",
                new { version = 1, data = new { name = "Sefeq", kind = "legal", country = "PL", taxId = "1111111111", isActive = false } });
            Assert.True(changed.StatusCode == HttpStatusCode.OK, await changed.Content.ReadAsStringAsync(Ct));
        }

        var refused = await AddAsync(Customers, new() { ["name"] = "Sefeq again", ["country"] = "PL", ["taxId"] = "1111111111" });

        var problem = await ProblemAsync(refused, HttpStatusCode.Conflict, code);
        Assert.Contains(says, problem.GetProperty("title").GetString()!, StringComparison.Ordinal);
        Assert.Equal("Sefeq", problem.GetProperty("party").GetString());
        Assert.Equal(id, problem.GetProperty("existingPartyId").GetGuid());
        Assert.Contains(says, problem.GetProperty("errors").GetProperty("/taxId")[0].GetString()!, StringComparison.Ordinal);
    }

    private static object Limit() => new { amount = "100", currency = "PLN" };

    private Task<HttpResponseMessage> AddAsync(string path, Dictionary<string, object?> data) =>
        BffHarness.PostJsonAsync(_cashier, path, new { data });

    private async Task<Guid> AdminAddsAsync(string path, string name, string? taxId)
    {
        var data = new Dictionary<string, object?> { ["name"] = name, ["country"] = "PL" };
        if (taxId is not null)
        {
            data["taxId"] = taxId;
        }

        var created = await _harness.PostJsonAsync(path, new { data });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<Guid> GroupAsync(string name)
    {
        var created = await _harness.PostJsonAsync("/api/parties/groups", new { name, parentId = (Guid?)null });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<long> PartiesAsync()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM parties.parties WHERE tenant_id = '{_tenant.Value}'", Ct);
    }

    private static async Task<JsonElement> ProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == status, body);
        var problem = BffHarness.Json(body);
        Assert.Equal(code, problem.GetProperty("code").GetString());
        return problem;
    }
}
