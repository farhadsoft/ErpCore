using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Parties;

/// <summary>
/// <c>IPartyQuery.GetAsync</c> as sales calls it: the party with the address a document prints (primary billing, else primary
/// registered) and null for another company's party.
/// </summary>
public sealed class PartyQueryTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;
    private TenantId _tenant;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"party-query-{Guid.NewGuid():N}@example.com";
        _tenant = await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task The_primary_billing_address_wins_over_the_registered_one()
    {
        var id = await CreateCustomerAsync("Acme Sp. z o.o.");
        Assert.Equal(HttpStatusCode.Created, (await AddAddressAsync(id, "registered", "Office 1")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await AddAddressAsync(id, "billing", "Invoice 1")).StatusCode);

        var party = await ReadAsync(_tenant, id);
        Assert.NotNull(party);
        Assert.Equal("Acme Sp. z o.o.", party.Name);
        Assert.Equal("1111111111", party.TaxId);
        Assert.True(party.IsCustomer);
        Assert.False(party.IsSupplier);
        Assert.True(party.IsActive);
        Assert.Equal("Invoice 1", party.Address?.Line1);
    }

    [Fact]
    public async Task Without_a_billing_address_the_registered_one_is_used()
    {
        var id = await CreateCustomerAsync("Beta");
        Assert.Equal(HttpStatusCode.Created, (await AddAddressAsync(id, "registered", "Office 2")).StatusCode);

        Assert.Equal("Office 2", (await ReadAsync(_tenant, id))?.Address?.Line1);
    }

    [Fact]
    public async Task Another_companys_party_is_null()
    {
        var id = await CreateCustomerAsync("Gamma");

        Assert.Null(await ReadAsync(TenantId.New(), id));
    }

    [Fact]
    public async Task A_credit_limit_with_a_fraction_of_a_cent_is_refused()
    {
        var response = await _harness.PostJsonAsync(
            "/api/metadata/records/customer",
            new
            {
                data = new Dictionary<string, object?>
                {
                    ["name"] = "Precise Ltd",
                    ["kind"] = "legal",
                    ["country"] = "PL",
                    ["creditLimit"] = new { amount = "1.505", currency = "PLN" },
                },
            });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal("metadata.record_invalid", problem.RootElement.GetProperty("code").GetString());
        Assert.NotEmpty(problem.RootElement.GetProperty("errors").GetProperty("/creditLimit").EnumerateArray());
    }

    [Fact]
    public async Task A_credit_limit_at_two_decimals_is_accepted_and_read_back_at_two()
    {
        var created = await _harness.PostJsonAsync(
            "/api/metadata/records/customer",
            new
            {
                data = new Dictionary<string, object?>
                {
                    ["name"] = "Exact Ltd",
                    ["kind"] = "legal",
                    ["country"] = "PL",
                    ["creditLimit"] = new { amount = "1.50", currency = "PLN" },
                },
            });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        var party = await _harness.Client.GetFromJsonAsync<JsonElement>($"/api/parties/{id}", Ct);
        Assert.Equal("1.50", party.GetProperty("creditLimit").GetProperty("amount").GetString());
    }

    private async Task<PartyInfo?> ReadAsync(TenantId tenant, Guid id)
    {
        // The host's own scope with the company published, exactly as a request resolves it: the same context, naming convention
        // and tenant interceptor, so the read is subject to the table's row-level policy.
        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = tenant;
        return await scope.ServiceProvider.GetRequiredService<IPartyQuery>().GetAsync(id, Ct);
    }

    private async Task<Guid> CreateCustomerAsync(string name)
    {
        var response = await _harness.PostJsonAsync(
            "/api/metadata/records/customer",
            new
            {
                data = new Dictionary<string, object?>
                {
                    ["name"] = name,
                    ["kind"] = "legal",
                    ["country"] = "PL",
                    ["taxId"] = "1111111111",
                },
            });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> AddAddressAsync(Guid partyId, string kind, string line1) =>
        _harness.PostJsonAsync(
            $"/api/parties/{partyId}/addresses",
            new { kind, line1, line2 = (string?)null, city = "Warsaw", postalCode = "00-001", country = "PL", isPrimary = true });
}
