using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Audit;

/// <summary>
/// The trail records what the modules write, with the actor and the company, and never with a secret in it. The tables are append-only
/// for every role.
/// </summary>
public sealed class AuditTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly string[] AccountantRole = ["Accountant"];

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_role_change_is_recorded_with_the_actor_and_the_company()
    {
        var admin = $"audit-admin-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);

        var invited = $"audit-user-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);
        await _harness.AcceptInvitationAsync(invited);
        var members = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/identity/members", Ct);
        var membership = members.EnumerateArray().Single(m => m.GetProperty("email").GetString() == invited).GetProperty("membershipId").GetGuid();

        Assert.Equal(HttpStatusCode.NoContent, (await _harness.PutJsonAsync($"/api/identity/members/{membership}/roles", new { roles = AccountantRole })).StatusCode);

        var entries = (await _harness.Client.GetFromJsonAsync<JsonElement>("/api/audit/entries?entityType=MembershipRole", Ct)).GetProperty("items");
        Assert.NotEmpty(entries.EnumerateArray());
        Assert.Contains(entries.EnumerateArray(), entry => entry.GetProperty("action").GetString() == "Deleted");

        // The removed role keeps what it was as the old values, and has no new ones.
        var deleted = entries.EnumerateArray().First(entry => entry.GetProperty("action").GetString() == "Deleted");
        var changes = deleted.GetProperty("changes").EnumerateArray().ToList();
        Assert.Contains(changes, change => change.GetProperty("field").GetString() == "MembershipId" && change.GetProperty("old").GetString() == membership.ToString());
        Assert.Contains(changes, change => change.GetProperty("field").GetString() == "RoleId" && change.GetProperty("old").GetString() is { Length: > 0 });
        Assert.All(changes, change => Assert.Equal(JsonValueKind.Null, change.GetProperty("new").ValueKind));
        Assert.Contains(entries.EnumerateArray(), entry => entry.GetProperty("action").GetString() == "Created");
    }

    [Fact]
    public async Task A_created_user_is_recorded_without_its_password_hash_and_with_the_address_as_personal()
    {
        var email = $"audit-signup-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(email, "Acme");

        await using var owner = new NpgsqlConnection(postgres.MigrationsConnectionString);
        await owner.OpenAsync(Ct);
        var entries = await TestDatabase.StringsAsync(
            owner,
            // This user's own creation entry: the newest AppUser entry of the shared database may be another test's user, or a later
            // update of this one, which carries no PasswordHash.
            $"SELECT changes::text FROM audit.global_entries WHERE entity_type = 'AppUser' AND action = 'Created' AND entity_id = (SELECT id::text FROM identity.\"AspNetUsers\" WHERE email = '{email}')",
            Ct);

        var json = Assert.Single(entries);
        using var changes = JsonDocument.Parse(json);
        var fields = changes.RootElement.EnumerateArray().ToDictionary(
            change => change.GetProperty("field").GetString()!,
            change => change.GetProperty("new").GetString());

        // A hash and a security stamp are secrets; the address and the user name are personal data.
        Assert.Equal("***", fields["PasswordHash"]);
        Assert.Equal("***", fields["SecurityStamp"]);
        Assert.Equal("[personal]", fields["Email"]);
        Assert.Equal("[personal]", fields["UserName"]);
        // Case-insensitive: Identity's upper-cased copies (NormalizedEmail, NormalizedUserName) are the same address.
        Assert.DoesNotContain(email, json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_trail_of_a_company_needs_its_permission()
    {
        var admin = $"audit-perm-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);

        // Sales has no audit permission; Accountant does.
        var sales = $"audit-sales-{Guid.NewGuid():N}@example.com";
        var accountant = $"audit-acc-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(sales, ["Sales"])).StatusCode);
        await _harness.AcceptInvitationAsync(sales);
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(accountant, ["Accountant"])).StatusCode);
        await _harness.AcceptInvitationAsync(accountant);

        var seller = _harness.NewBrowser();
        await BffHarness.LoginAsync(seller, sales);
        Assert.Equal(HttpStatusCode.Forbidden, (await seller.GetAsync("/api/audit/entries", Ct)).StatusCode);

        var auditor = _harness.NewBrowser();
        await BffHarness.LoginAsync(auditor, accountant);
        Assert.Equal(HttpStatusCode.OK, (await auditor.GetAsync("/api/audit/entries", Ct)).StatusCode);
    }

    [Fact]
    public async Task A_record_with_a_personal_field_has_that_value_blanked_out_and_the_rest_kept()
    {
        var admin = $"audit-record-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);

        // A company field that is not personal data, next to the definition's name and email, which are.
        Assert.Equal(
            HttpStatusCode.Created,
            (await _harness.PostJsonAsync(
                "/api/metadata/entities/customer/overlay",
                new
                {
                    baseVersion = 0,
                    patch = new object[]
                    {
                        new
                        {
                            op = "add",
                            path = "/customFields/-",
                            value = new { name = "x_discount_percent", type = "number", label = new { en = "Discount" } },
                        },
                    },
                })).StatusCode);

        Assert.Equal(
            HttpStatusCode.Created,
            (await _harness.PostJsonAsync(
                "/api/metadata/records/customer",
                new
                {
                    data = new Dictionary<string, object?>
                    {
                        ["name"] = "Acme",
                        ["country"] = "PL",
                        ["email"] = "buyer@example.com",
                        ["x_discount_percent"] = "12.5",
                    },
                })).StatusCode);

        await using var owner = new NpgsqlConnection(postgres.MigrationsConnectionString);
        await owner.OpenAsync(Ct);
        var changes = await TestDatabase.StringsAsync(
            owner,
            "SELECT changes::text FROM audit.entries WHERE entity_type = 'Party' ORDER BY occurred_at DESC LIMIT 1",
            Ct);

        using var document = JsonDocument.Parse(Assert.Single(changes));
        var changesByField = document.RootElement.EnumerateArray()
            .ToDictionary(change => change.GetProperty("field").GetString()!, change => change.GetProperty("new").GetString());

        Assert.Equal("[personal]", changesByField["Email"]);
        Assert.Equal("[personal]", changesByField["Name"]);
        Assert.Equal("PL", changesByField["Country"]);

        using var stored = JsonDocument.Parse(changesByField["Custom"]!);
        Assert.Equal("12.5", stored.RootElement.GetProperty("x_discount_percent").GetString());
        Assert.DoesNotContain("buyer@example.com", string.Join('\n', changesByField.Values), StringComparison.Ordinal);
    }

    // The maintainer may change only `changes` and may delete; TRUNCATE is refused by its grants and, behind them, the trigger.
    // Its DELETE is the retention path, so that row has no maintainer expectation here (AuditMaintenanceTests covers it).
    [Theory]
    [InlineData("UPDATE audit.entries SET action = 'Updated'", PostgresErrorCodes.InsufficientPrivilege)]
    [InlineData("DELETE FROM audit.entries", null)]
    [InlineData("TRUNCATE audit.entries", PostgresErrorCodes.InsufficientPrivilege)]
    [InlineData("UPDATE audit.global_entries SET action = 'Updated'", PostgresErrorCodes.InsufficientPrivilege)]
    [InlineData("DELETE FROM audit.global_entries", null)]
    [InlineData("TRUNCATE audit.global_entries", PostgresErrorCodes.InsufficientPrivilege)]
    public async Task The_audit_tables_are_append_only_for_every_role(string statement, string? byMaintainerState)
    {
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, TenantId.New(), Ct);
        var byApp = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(app, statement, Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, byApp.SqlState);

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var byOwner = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(owner, statement, Ct));
        Assert.Equal(PostgresErrorCodes.RestrictViolation, byOwner.SqlState);

        if (byMaintainerState is not null)
        {
            await using var maintainer = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
            await TestDatabase.ExecuteAsync(maintainer, "SET ROLE erpcore_audit_maintainer", Ct);
            var byMaintainer = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(maintainer, statement, Ct));
            Assert.Equal(byMaintainerState, byMaintainer.SqlState);
        }
    }
}
