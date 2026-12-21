using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// The tenant the session works for: the one the login picked, another one the user belongs to after a switch, and nothing at all
/// once the membership is disabled. The switch is a server-side refresh, so the browser never sees a token.
/// </summary>
public sealed class TenancyTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task The_session_starts_in_the_company_of_the_sign_up_and_lists_it()
    {
        var email = $"ten-{Guid.NewGuid():N}@example.com";
        var tenant = await _harness.SignUpAsync(email, "First Co");
        await _harness.ConfirmAsync(email);
        await _harness.LoginAsync(email);

        Assert.Equal(tenant.Value, (await _harness.UserAsync()).GetProperty("tenantId").GetGuid());

        var tenants = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/identity/me/tenants", Ct);
        var only = Assert.Single(tenants.EnumerateArray().ToList());
        Assert.Equal(tenant.Value, only.GetProperty("tenantId").GetGuid());
        Assert.Equal("First Co", only.GetProperty("name").GetString());
    }

    [Fact]
    public async Task A_second_membership_appears_in_the_list_and_the_session_switches_to_it()
    {
        var email = $"switch-{Guid.NewGuid():N}@example.com";
        var first = await _harness.SignUpAsync(email, "First Co");
        await _harness.ConfirmAsync(email);
        await _harness.LoginAsync(email);
        var second = await AddMembershipAsync(email, "Second Co");

        var tenants = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/identity/me/tenants", Ct);
        Assert.Equal(["First Co", "Second Co"], tenants.EnumerateArray().Select(t => t.GetProperty("name").GetString()).Order(StringComparer.Ordinal));

        var switched = await _harness.SwitchAsync(second);

        Assert.Equal(HttpStatusCode.NoContent, switched.StatusCode);
        Assert.Equal(second.Value, (await _harness.UserAsync()).GetProperty("tenantId").GetGuid());
    }

    [Fact]
    public async Task Switching_to_a_company_the_user_does_not_belong_to_is_refused_and_the_session_stays()
    {
        var email = $"nope-{Guid.NewGuid():N}@example.com";
        var tenant = await _harness.SignUpAsync(email, "First Co");
        await _harness.ConfirmAsync(email);
        await _harness.LoginAsync(email);
        var foreign = TenantId.New();

        var refused = await _harness.SwitchAsync(foreign);

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        var problem = BffHarness.Json(await refused.Content.ReadAsStringAsync(Ct));
        Assert.Equal("tenancy.membership_inactive", problem.GetProperty("code").GetString());
        Assert.Equal(tenant.Value, (await _harness.UserAsync()).GetProperty("tenantId").GetGuid());
    }

    [Fact]
    public async Task A_disabled_membership_ends_access_when_the_cached_decision_expires()
    {
        var email = $"disable-{Guid.NewGuid():N}@example.com";
        var first = await _harness.SignUpAsync(email, "First Co");
        await _harness.ConfirmAsync(email);
        await _harness.LoginAsync(email);
        var second = await AddMembershipAsync(email, "Second Co");
        Assert.Equal(HttpStatusCode.NoContent, (await _harness.SwitchAsync(second)).StatusCode);

        // One request with the new company fills the access cache; then the membership is disabled behind the session's back.
        Assert.Equal(HttpStatusCode.OK, (await _harness.Client.GetAsync("/bff/user", Ct)).StatusCode);
        await DisableMembershipAsync(email, second);

        // Inside the cache's minute the previous answer stands; once it is stale the membership is read again.
        _harness.Clock.Advance(TimeSpan.FromSeconds(30));
        var stillAllowed = await _harness.Client.GetAsync("/bff/user", Ct);
        Assert.True(
            stillAllowed.StatusCode == HttpStatusCode.OK,
            $"+30s should use the cached decision but answered {(int) stillAllowed.StatusCode}: {await stillAllowed.Content.ReadAsStringAsync(Ct)}");

        _harness.Clock.Advance(TimeSpan.FromSeconds(31));
        var refused = await _harness.Client.GetAsync("/bff/user", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("tenancy.membership_inactive", BffHarness.Json(await refused.Content.ReadAsStringAsync(Ct)).GetProperty("code").GetString());

        // The company was revoked, not the person: signing in again lands in the company that is still active.
        await _harness.LoginAsync(email);
        Assert.Equal(first.Value, (await _harness.UserAsync()).GetProperty("tenantId").GetGuid());
    }

    /// <summary>Adds a company the user is an active member of, through the owner connection (row-level security does not apply).</summary>
    private async Task<TenantId> AddMembershipAsync(string email, string company)
    {
        var tenant = TenantId.New();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var transaction = await owner.BeginTransactionAsync(Ct);
        await TestDatabase.ExecuteAsync(owner, "SET LOCAL session_replication_role = replica", Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO identity.tenants (id, name, country_code, base_currency, created_at) VALUES ('{tenant.Value}', '{company}', 'PL', 'PLN', now())",
            Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"""
            INSERT INTO identity.tenant_memberships (id, user_id, tenant_id, status, created_at)
            SELECT gen_random_uuid(), id, '{tenant.Value}', 'Active', now() FROM identity."AspNetUsers" WHERE email = '{email}'
            """,
            Ct);
        await transaction.CommitAsync(Ct);
        return tenant;
    }

    private async Task DisableMembershipAsync(string email, TenantId tenant)
    {
        await using var owner = new NpgsqlConnection(postgres.MigrationsConnectionString);
        await owner.OpenAsync(Ct);

        // The owner bypasses row-level security but not the guard trigger: publish the company, as an administrator inside it would.
        await TestDatabase.ExecuteAsync(owner, $"SELECT set_config('app.tenant_id', '{tenant.Value}', false)", Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"UPDATE identity.tenant_memberships SET status = 'Disabled' WHERE tenant_id = '{tenant.Value}' AND user_id = (SELECT id FROM identity.\"AspNetUsers\" WHERE email = '{email}')",
            Ct);
    }
}
