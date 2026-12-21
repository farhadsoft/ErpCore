using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Identity;

/// <summary>
/// The company legal details (PR 1): IBAN, a second tax number, the legal form and the e-qaimə switch. They have their own
/// request, so the eight-field profile form never blanks them; an IBAN is checksum-checked; a new company issues e-qaimə; the profile
/// query carries them; only a holder of <c>identity.company.manage</c> may save them.
/// </summary>
public sealed class CompanyLegalDetailsTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    // Valid IBANs: the published example accounts of their banking associations (mod-97 remainder 1).
    private const string AzIban = "AZ21NABZ00000000137010001944";

    private const string PlIban = "PL61109010140000071219812874";

    private BffHarness _harness = null!;

    private TenantId _tenant;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"legal-{Guid.NewGuid():N}@example.com";
        _tenant = await _harness.SignUpAsync(admin, "Seller MMC");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task The_company_legal_details_are_saved_and_read_back()
    {
        var saved = await _harness.PutJsonAsync(
            "/api/identity/company/legal",
            new { iban = "az21 nabz 0000 0000 1370 1000 1944", secondTaxId = "1234567891", legalForm = "MMC", issueEQaime = false });
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);

        var profile = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/identity/company", Ct);
        Assert.Equal(AzIban, profile.GetProperty("iban").GetString());
        Assert.Equal("1234567891", profile.GetProperty("secondTaxId").GetString());
        Assert.Equal("MMC", profile.GetProperty("legalForm").GetString());
        Assert.False(profile.GetProperty("issueEQaime").GetBoolean());

        // A changed IBAN redirects payments: the trail says so, with the last four characters only, never the whole number.
        // The harness clock is frozen, so both saves would stamp the same occurred_at and "newest" would be a tie (GH #728).
        _harness.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await _harness.PutJsonAsync("/api/identity/company/legal", new { iban = PlIban, issueEQaime = true })).StatusCode);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        var trail = await TestDatabase.StringsAsync(
            owner,
            $"SELECT changes::text FROM audit.entries WHERE entity_type = 'identity.company' AND tenant_id = '{_tenant.Value}' AND action = 'legal_updated' ORDER BY occurred_at DESC LIMIT 1",
            Ct);
        var changes = Assert.Single(trail);
        using var document = JsonDocument.Parse(changes);
        var iban = Assert.Single(document.RootElement.EnumerateArray(), change => change.GetProperty("field").GetString() == "ibanLastFour");
        Assert.Equal("1944", iban.GetProperty("old").GetString());
        Assert.Equal("2874", iban.GetProperty("new").GetString());
        Assert.DoesNotContain(AzIban, changes, StringComparison.Ordinal);
        Assert.DoesNotContain(PlIban, changes, StringComparison.Ordinal);

        // An empty value clears the field.
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await _harness.PutJsonAsync("/api/identity/company/legal", new { iban = "", legalForm = " ", issueEQaime = true })).StatusCode);
        var cleared = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/identity/company", Ct);
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("iban").ValueKind);
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("legalForm").ValueKind);
        Assert.True(cleared.GetProperty("issueEQaime").GetBoolean());
    }

    [Fact]
    public async Task A_stale_company_form_does_not_blank_the_legal_details()
    {
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await _harness.PutJsonAsync(
                "/api/identity/company/legal",
                new { iban = AzIban, secondTaxId = "1234567891", legalForm = "MMC", issueEQaime = false })).StatusCode);

        // What a web bundle built before the legal details existed sends: the eight profile fields and nothing else.
        var stale = await _harness.PutJsonAsync(
            "/api/identity/company",
            new { name = "Seller MMC", taxId = "1234567890", addressLine1 = "Nizami 1", city = "Bakı" });
        Assert.Equal(HttpStatusCode.NoContent, stale.StatusCode);

        var profile = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/identity/company", Ct);
        Assert.Equal("Nizami 1", profile.GetProperty("addressLine1").GetString());
        Assert.Equal(AzIban, profile.GetProperty("iban").GetString());
        Assert.Equal("1234567891", profile.GetProperty("secondTaxId").GetString());
        Assert.Equal("MMC", profile.GetProperty("legalForm").GetString());
        Assert.False(profile.GetProperty("issueEQaime").GetBoolean());
    }

    [Theory]
    [InlineData("AZ22NABZ00000000137010001944")]
    [InlineData("AZ21NABZ0000000013701000194X")]
    [InlineData("1234567890")]
    [InlineData("AZ21NABZ00000000137010001944AZ21NABZ")]
    public async Task An_invalid_iban_is_refused(string iban)
    {
        var refused = await _harness.PutJsonAsync("/api/identity/company/legal", new { iban, issueEQaime = true });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("identity.company_invalid", problem.GetProperty("code").GetString());
        var profile = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/identity/company", Ct);
        Assert.Equal(JsonValueKind.Null, profile.GetProperty("iban").ValueKind);
    }

    [Fact]
    public async Task A_new_company_issues_eqaime_by_default()
    {
        var profile = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/identity/company", Ct);

        Assert.True(profile.GetProperty("issueEQaime").GetBoolean());
        Assert.Equal(JsonValueKind.Null, profile.GetProperty("iban").ValueKind);
        Assert.Equal(JsonValueKind.Null, profile.GetProperty("secondTaxId").ValueKind);
        Assert.Equal(JsonValueKind.Null, profile.GetProperty("legalForm").ValueKind);

        // The column's own default, the one every company that existed before the migration got.
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        var defaults = await TestDatabase.StringsAsync(
            owner,
            "SELECT column_default FROM information_schema.columns WHERE table_schema = 'identity' AND table_name = 'tenants' AND column_name = 'issue_eqaime'",
            Ct);
        Assert.Equal("true", Assert.Single(defaults));
    }

    [Fact]
    public async Task The_tenant_profile_query_carries_the_legal_details()
    {
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await _harness.PutJsonAsync(
                "/api/identity/company/legal",
                new { iban = AzIban, secondTaxId = "1234567891", legalForm = "MMC", issueEQaime = false })).StatusCode);

        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = _tenant;
        var profile = await scope.ServiceProvider.GetRequiredService<ITenantProfileQuery>().GetCurrentAsync(Ct);

        Assert.NotNull(profile);
        Assert.Equal(AzIban, profile.Iban);
        Assert.Equal("1234567891", profile.SecondTaxId);
        Assert.Equal("MMC", profile.LegalForm);
        Assert.False(profile.IssueEQaime);
    }

    [Fact]
    public async Task Saving_legal_details_needs_company_manage()
    {
        var invited = $"sales-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);
        await _harness.AcceptInvitationAsync(invited);
        var member = _harness.NewBrowser();
        await BffHarness.LoginAsync(member, invited);

        var refused = await BffHarness.PutJsonAsync(member, "/api/identity/company/legal", new { iban = AzIban, issueEQaime = false });

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        var profile = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/identity/company", Ct);
        Assert.Equal(JsonValueKind.Null, profile.GetProperty("iban").ValueKind);
        Assert.True(profile.GetProperty("issueEQaime").GetBoolean());
    }
}
