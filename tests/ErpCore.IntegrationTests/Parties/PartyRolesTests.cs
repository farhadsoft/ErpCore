using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.SharedKernel;

namespace ErpCore.IntegrationTests.Parties;

/// <summary>
/// The customer and supplier views of one party: a tax ID belongs to one party per company, a second attempt says which party
/// already owns it, and the role endpoint turns that customer into a supplier without a second row. The address book and contacts
/// go through the party endpoints because the generic form has no list field.
/// </summary>
public sealed class PartyRolesTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;
    private TenantId _tenant;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"parties-{Guid.NewGuid():N}@example.com";
        _tenant = await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_customer_can_become_a_supplier_without_a_second_party()
    {
        var (id, taxId) = await CreateCustomerAsync("Acme", "111-111-11-11");
        Assert.Equal("1111111111", taxId);

        var duplicate = await _harness.PostJsonAsync(
            "/api/metadata/records/supplier",
            new { data = new Dictionary<string, object?> { ["name"] = "Acme", ["country"] = "PL", ["taxId"] = "1111111111" } });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        using var problem = JsonDocument.Parse(await duplicate.Content.ReadAsStringAsync(Ct));
        Assert.Equal("parties.tax_id_taken", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(id, problem.RootElement.GetProperty("existingPartyId").GetGuid());
        Assert.Equal("Acme", problem.RootElement.GetProperty("party").GetString());
        Assert.True(problem.RootElement.GetProperty("partyActive").GetBoolean());
        Assert.Equal("1111111111", problem.RootElement.GetProperty("taxId").GetString());

        var granted = await _harness.PostJsonAsync($"/api/parties/{id}/roles", new { role = "supplier" });
        Assert.Equal(HttpStatusCode.OK, granted.StatusCode);
        var party = await granted.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.True(party.GetProperty("isCustomer").GetBoolean());
        Assert.True(party.GetProperty("isSupplier").GetBoolean());

        // The supplier list is a second view of the same row, not a second party.
        var suppliers = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/metadata/records/supplier", Ct);
        Assert.Equal(id, suppliers.GetProperty("items").EnumerateArray().Single().GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task An_invalid_tax_id_names_the_field_and_stores_nothing()
    {
        var response = await _harness.PostJsonAsync(
            "/api/metadata/records/customer",
            new { data = new Dictionary<string, object?> { ["name"] = "Acme", ["country"] = "PL", ["taxId"] = "1111111112" } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("parties.tax_id_invalid", problem.RootElement.GetProperty("code").GetString());
        Assert.NotEmpty(problem.RootElement.GetProperty("errors").GetProperty("/taxId").EnumerateArray());

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(
            0,
            await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM parties.parties WHERE tenant_id = '{_tenant.Value}'", Ct));
    }

    [Fact]
    public async Task The_party_row_is_the_customer_and_holds_the_normalized_tax_id()
    {
        var (id, _) = await CreateCustomerAsync("Acme", "PL 111-111-11-11");

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(
            ["1111111111|true|false"],
            await TestDatabase.StringsAsync(
                owner,
                $"SELECT tax_id || '|' || is_customer::text || '|' || is_supplier::text FROM parties.parties WHERE id = '{id}'",
                Ct));
    }

    [Fact]
    public async Task A_warehouse_member_cannot_create_a_customer()
    {
        var member = $"warehouse-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(member, ["Warehouse"])).StatusCode);
        await _harness.AcceptInvitationAsync(member);

        var browser = _harness.NewBrowser();
        await BffHarness.LoginAsync(browser, member);

        var created = await BffHarness.PostJsonAsync(
            browser,
            "/api/metadata/records/customer",
            new { data = new Dictionary<string, object?> { ["name"] = "Acme", ["country"] = "PL" } });

        Assert.Equal(HttpStatusCode.Forbidden, created.StatusCode);
    }

    [Fact]
    public async Task Addresses_and_contacts_round_trip_and_a_new_primary_replaces_the_old()
    {
        var (id, _) = await CreateCustomerAsync("Acme", null);

        var first = await _harness.PostJsonAsync($"/api/parties/{id}/addresses", Address("Main 1", primary: true));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var firstId = (await first.Content.ReadFromJsonAsync<JsonElement>(Ct))
            .GetProperty("addresses").EnumerateArray().Single().GetProperty("id").GetGuid();

        var second = await _harness.PostJsonAsync($"/api/parties/{id}/addresses", Address("Main 2", primary: true));
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        var addresses = (await second.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("addresses").EnumerateArray().ToList();
        Assert.Equal(2, addresses.Count);
        Assert.Equal(firstId, addresses.Single(address => !address.GetProperty("isPrimary").GetBoolean()).GetProperty("id").GetGuid());
        Assert.Equal("Main 2", addresses.Single(address => address.GetProperty("isPrimary").GetBoolean()).GetProperty("line1").GetString());

        var contact = await _harness.PostJsonAsync(
            $"/api/parties/{id}/contacts",
            new { name = "Jane Buyer", role = "Purchasing", email = "jane@example.com", phone = (string?)null });
        Assert.Equal(HttpStatusCode.Created, contact.StatusCode);
        var contactId = (await contact.Content.ReadFromJsonAsync<JsonElement>(Ct))
            .GetProperty("contacts").EnumerateArray().Single().GetProperty("id").GetGuid();

        var changed = await _harness.PutJsonAsync(
            $"/api/parties/{id}/contacts/{contactId}",
            new { name = "Jane Doe", role = "Purchasing", email = "jane@example.com", phone = "+48 500 000 000" });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(
            "Jane Doe",
            (await changed.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("contacts").EnumerateArray().Single().GetProperty("name").GetString());

        var delete = new HttpRequestMessage(HttpMethod.Delete, $"/api/parties/{id}/contacts/{contactId}");
        delete.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(_harness.Client));
        var removed = await _harness.Client.SendAsync(delete, Ct);
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.Empty((await removed.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("contacts").EnumerateArray());
    }

    [Fact]
    public async Task An_address_without_a_city_is_refused_by_field()
    {
        var (id, _) = await CreateCustomerAsync("Acme", null);

        var response = await _harness.PostJsonAsync(
            $"/api/parties/{id}/addresses",
            new { kind = "registered", line1 = "Main 1", line2 = (string?)null, city = "", postalCode = "00-001", country = "PL", isPrimary = true });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("parties.address_invalid", problem.RootElement.GetProperty("code").GetString());
        Assert.NotEmpty(problem.RootElement.GetProperty("errors").GetProperty("/city").EnumerateArray());
    }

    private async Task<(Guid Id, string? TaxId)> CreateCustomerAsync(string name, string? taxId)
    {
        var data = new Dictionary<string, object?> { ["name"] = name, ["country"] = "PL" };
        if (taxId is not null)
        {
            data["taxId"] = taxId;
        }

        var created = await _harness.PostJsonAsync("/api/metadata/records/customer", new { data });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
        return (body.GetProperty("id").GetGuid(), body.GetProperty("data").GetProperty("taxId").GetString());
    }

    private static object Address(string line1, bool primary) => new
    {
        kind = "registered",
        line1,
        line2 = (string?)null,
        city = "Warsaw",
        postalCode = "00-001",
        country = "PL",
        isPrimary = primary,
    };
}
