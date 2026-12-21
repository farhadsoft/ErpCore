using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Metadata;

/// <summary>
/// The permission of a record route depends on the entity, not on the route: an entity kept in <c>metadata.records</c> still needs
/// the metadata record permission, and an entity a module stores needs that module's permission. A member without it gets 403 on
/// every operation, and holding the metadata permissions is not a way around a module's own check.
/// </summary>
public sealed class RecordEndpointPermissionTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Entity = "x_contract";

    private BffHarness _harness = null!;

    private Guid _recordId;

    private Guid _customerId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"records-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);

        var overlay = await _harness.PostJsonAsync(
            $"/api/metadata/entities/{Entity}/overlay",
            new
            {
                baseVersion = 0,
                patch = new object[]
                {
                    new
                    {
                        op = "add",
                        path = "/customFields/-",
                        value = new
                        {
                            name = "x_name",
                            type = "string",
                            required = true,
                            label = new { en = "Name" },
                        },
                    },
                },
            });
        Assert.Equal(HttpStatusCode.Created, overlay.StatusCode);

        var created = await _harness.PostJsonAsync(
            $"/api/metadata/records/{Entity}",
            new { data = new Dictionary<string, object?> { ["x_name"] = "Acme" } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        _recordId = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        // The bound entity the permission tests try to reach with the metadata permissions.
        var customer = await _harness.PostJsonAsync(
            "/api/metadata/records/customer",
            new { data = new Dictionary<string, object?> { ["name"] = "Acme", ["country"] = "PL" } });
        Assert.Equal(HttpStatusCode.Created, customer.StatusCode);
        _customerId = (await customer.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Theory]
    [InlineData("list")]
    [InlineData("get")]
    [InlineData("create")]
    [InlineData("update")]
    public async Task A_member_without_the_record_permissions_is_refused_on_every_operation(string operation)
    {
        var member = await MemberWithRoleAsync("Warehouse");
        await GrantOnlyAsync(
            member.Email,
            "metadata.definitions.read");

        Assert.Equal(HttpStatusCode.Forbidden, await SendAsync(member.Browser, operation));
    }

    [Theory]
    [InlineData("create")]
    [InlineData("update")]
    public async Task A_member_holding_the_record_read_permission_still_cannot_write(string operation)
    {
        // The Warehouse role carries metadata.records.read but not metadata.records.write.
        var member = await MemberWithRoleAsync("Warehouse");

        Assert.Equal(HttpStatusCode.Forbidden, await SendAsync(member.Browser, operation));
    }

    [Fact]
    public async Task A_refused_write_names_its_code_and_the_missing_permission()
    {
        var member = await MemberWithRoleAsync("Warehouse");

        var created = await BffHarness.PostJsonAsync(
            member.Browser,
            $"/api/metadata/records/{Entity}",
            new { data = new Dictionary<string, object?>() });

        Assert.Equal(HttpStatusCode.Forbidden, created.StatusCode);
        using var problem = JsonDocument.Parse(await created.Content.ReadAsStringAsync(Ct));
        Assert.Equal("metadata.forbidden", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal("metadata.records.write", problem.RootElement.GetProperty("permission").GetString());
    }

    [Fact]
    public async Task A_member_holding_the_record_read_permission_can_read_and_list()
    {
        var member = await MemberWithRoleAsync("Warehouse");

        Assert.Equal(HttpStatusCode.OK, await SendAsync(member.Browser, "list"));
        Assert.Equal(HttpStatusCode.OK, await SendAsync(member.Browser, "get"));
    }

    [Fact]
    public async Task Metadata_record_permissions_do_not_apply_to_a_bound_entity()
    {
        var member = await MemberWithRoleAsync("Warehouse");
        await GrantOnlyAsync(member.Email, "metadata.definitions.read", "metadata.records.read");

        // The company's own entity still answers under the metadata permission.
        Assert.Equal(HttpStatusCode.OK, (await member.Browser.GetAsync($"/api/metadata/records/{Entity}", Ct)).StatusCode);

        // The customer does not: reading it needs parties.read, not metadata.records.read.
        Assert.Equal(HttpStatusCode.Forbidden, (await member.Browser.GetAsync("/api/metadata/records/customer", Ct)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await member.Browser.GetAsync($"/api/metadata/records/customer/{_customerId}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Metadata_record_write_does_not_let_a_member_create_a_customer()
    {
        var member = await MemberWithRoleAsync("Warehouse");
        await GrantOnlyAsync(
            member.Email,
            "metadata.definitions.read",
            "metadata.records.read",
            "metadata.records.write");

        var created = await BffHarness.PostJsonAsync(
            member.Browser,
            "/api/metadata/records/customer",
            new { data = new Dictionary<string, object?> { ["name"] = "Other", ["country"] = "PL" } });

        Assert.Equal(HttpStatusCode.Forbidden, created.StatusCode);
    }

    [Fact]
    public async Task Parties_read_allows_reading_a_customer_but_not_writing_one()
    {
        var member = await MemberWithRoleAsync("Warehouse");
        await GrantOnlyAsync(member.Email, "metadata.definitions.read", "parties.read");

        Assert.Equal(
            HttpStatusCode.OK,
            (await member.Browser.GetAsync($"/api/metadata/records/customer/{_customerId}", Ct)).StatusCode);

        var updated = await BffHarness.PutJsonAsync(
            member.Browser,
            $"/api/metadata/records/customer/{_customerId}",
            new { version = 1, data = new Dictionary<string, object?> { ["name"] = "Renamed", ["country"] = "PL" } });

        Assert.Equal(HttpStatusCode.Forbidden, updated.StatusCode);
    }

    /// <summary>Invites a member with the given starter role, accepts it and signs the member in.</summary>
    private async Task<Member> MemberWithRoleAsync(string role)
    {
        var email = $"{role.ToLowerInvariant()}-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(email, [role])).StatusCode);
        await _harness.AcceptInvitationAsync(email);

        var browser = _harness.NewBrowser();
        await BffHarness.LoginAsync(browser, email);
        return new Member(browser, email);
    }

    private async Task GrantOnlyAsync(string email, params string[] permissions)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var user = $"SELECT id FROM identity.\"AspNetUsers\" WHERE email = '{email}'";
        var tenant = $"SELECT tenant_id FROM identity.tenant_memberships WHERE user_id = ({user})";
        await TestDatabase.ExecuteAsync(owner, $"SELECT set_config('app.tenant_id', ({tenant})::text, false)", Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO identity.tenant_roles (id, tenant_id, name) SELECT gen_random_uuid(), ({tenant}), 'Reader' WHERE NOT EXISTS (SELECT 1 FROM identity.tenant_roles r WHERE r.tenant_id = ({tenant}) AND r.name = 'Reader')",
            Ct);
        var values = string.Join(", ", permissions.Select(permission => $"('{permission}')"));
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) SELECT r.id, p.permission, r.tenant_id FROM identity.tenant_roles r CROSS JOIN (VALUES {values}) AS p(permission) WHERE r.name = 'Reader' AND NOT EXISTS (SELECT 1 FROM identity.tenant_role_permissions x WHERE x.role_id = r.id AND x.permission = p.permission)",
            Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"DELETE FROM identity.membership_roles WHERE membership_id IN (SELECT id FROM identity.tenant_memberships WHERE user_id = ({user}))",
            Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO identity.membership_roles (membership_id, role_id, tenant_id) SELECT m.id, r.id, m.tenant_id FROM identity.tenant_memberships m JOIN identity.tenant_roles r ON r.tenant_id = m.tenant_id AND r.name = 'Reader' WHERE m.user_id = ({user})",
            Ct);
    }

    private async Task<HttpStatusCode> SendAsync(HttpClient browser, string operation)
    {
        var response = operation switch
        {
            "list" => await browser.GetAsync($"/api/metadata/records/{Entity}", Ct),
            "get" => await browser.GetAsync($"/api/metadata/records/{Entity}/{_recordId}", Ct),
            "create" => await BffHarness.PostJsonAsync(
                browser,
                $"/api/metadata/records/{Entity}",
                new { data = new Dictionary<string, object?> { ["x_name"] = "Other" } }),
            "update" => await BffHarness.PutJsonAsync(
                browser,
                $"/api/metadata/records/{Entity}/{_recordId}",
                new { version = 1, data = new Dictionary<string, object?> { ["x_name"] = "Renamed" } }),
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unknown record operation."),
        };

        return response.StatusCode;
    }

    /// <summary>One signed-in member: the browser holds its cookie session, the email names its row for role changes.</summary>
    private sealed record Member(HttpClient Browser, string Email);
}
