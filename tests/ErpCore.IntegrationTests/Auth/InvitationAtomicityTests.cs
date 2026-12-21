using System.Net;
using System.Text.Json;
using Npgsql;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// An invitation and its acceptance are one unit of work each: the user, the membership and its roles commit together, and the
/// invitation link writes the new password, the confirmed address and the accepted membership in one transaction. A failure after the
/// user row exists therefore leaves no orphan account, and a failed acceptance sets no password.
/// </summary>
public sealed class InvitationAtomicityTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        return _harness.InitializeAsync();
    }

    public ValueTask DisposeAsync() => _harness.DisposeAsync();

    [Fact]
    public async Task A_failed_invitation_leaves_no_user_behind()
    {
        await AdminAsync();
        var invited = $"atomic-new-{Guid.NewGuid():N}@example.com";

        await using var owner = new NpgsqlConnection(postgres.MigrationsConnectionString);
        await owner.OpenAsync(Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            """
            CREATE FUNCTION test_fail_membership() RETURNS trigger AS $$
            BEGIN RAISE EXCEPTION 'fault injection: the membership cannot be saved'; END;
            $$ LANGUAGE plpgsql;
            CREATE TRIGGER test_fail_membership BEFORE INSERT ON identity.tenant_memberships
              FOR EACH ROW EXECUTE FUNCTION test_fail_membership();
            """,
            Ct);
        try
        {
            var failed = await _harness.InviteAsync(invited, ["Sales"]);
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        }
        finally
        {
            await TestDatabase.ExecuteAsync(
                owner,
                "DROP TRIGGER IF EXISTS test_fail_membership ON identity.tenant_memberships; DROP FUNCTION IF EXISTS test_fail_membership();",
                Ct);
        }

        Assert.Equal(0, await CountAsync(owner, $"SELECT count(*) FROM identity.\"AspNetUsers\" WHERE email = '{invited}'"));
        Assert.Equal(0, await CountAsync(
            owner,
            $"SELECT count(*) FROM identity.tenant_memberships m JOIN identity.\"AspNetUsers\" u ON u.id = m.user_id WHERE u.email = '{invited}'"));
    }

    [Fact]
    public async Task Two_concurrent_invitations_of_one_address_produce_one_member()
    {
        await AdminAsync();
        var invited = $"atomic-race-{Guid.NewGuid():N}@example.com";

        var invites = await Task.WhenAll(
            _harness.InviteAsync(invited, ["Sales"]),
            _harness.InviteAsync(invited, ["Sales"]));

        Assert.True(
            invites.Any(response => response.StatusCode == HttpStatusCode.Created),
            string.Join(", ", await Task.WhenAll(invites.Select(async response => $"{(int) response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}"))));
        // The second sees the first one's pending invitation and is told to send that one again.
        var refused = invites.Single(response => response.StatusCode == HttpStatusCode.Conflict);
        using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync(Ct));
        Assert.Equal("identity.invitation_pending", problem.RootElement.GetProperty("code").GetString());

        await using var owner = new NpgsqlConnection(postgres.MigrationsConnectionString);
        await owner.OpenAsync(Ct);
        Assert.Equal(1, await CountAsync(owner, $"SELECT count(*) FROM identity.\"AspNetUsers\" WHERE email = '{invited}'"));
        Assert.Equal(1, await CountAsync(
            owner,
            $"SELECT count(*) FROM identity.tenant_memberships m JOIN identity.\"AspNetUsers\" u ON u.id = m.user_id WHERE u.email = '{invited}'"));
    }

    [Fact]
    public async Task A_failed_acceptance_leaves_no_password_and_the_invitation_pending()
    {
        await AdminAsync();

        // The invitation link writes the password, the confirmed address and the accepted membership: one transaction, so a failure
        // at the confirmation leaves neither a password nor an accepted membership behind.
        var invited = $"atomic-accept-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);
        var link = _harness.InvitationLinkFor(invited);

        await using var owner = new NpgsqlConnection(postgres.MigrationsConnectionString);
        await owner.OpenAsync(Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            """
            CREATE FUNCTION test_fail_confirm() RETURNS trigger AS $$
            BEGIN RAISE EXCEPTION 'fault injection: the confirmation cannot be saved'; END;
            $$ LANGUAGE plpgsql;
            CREATE TRIGGER test_fail_confirm BEFORE UPDATE ON identity."AspNetUsers"
              FOR EACH ROW WHEN (OLD.email_confirmed IS DISTINCT FROM NEW.email_confirmed)
              EXECUTE FUNCTION test_fail_confirm();
            """,
            Ct);
        HttpResponseMessage accepted;
        try
        {
            accepted = await BffHarness.PostInvitationLinkAsync(_harness.NewBrowser(), link, "An0ther!Passw0rd#");
        }
        finally
        {
            await TestDatabase.ExecuteAsync(
                owner,
                "DROP TRIGGER IF EXISTS test_fail_confirm ON identity.\"AspNetUsers\"; DROP FUNCTION IF EXISTS test_fail_confirm();",
                Ct);
        }

        Assert.Equal(HttpStatusCode.InternalServerError, accepted.StatusCode);
        Assert.Equal(
            ["|false"],
            await TestDatabase.StringsAsync(
                owner,
                $"SELECT coalesce(password_hash, '') || '|' || email_confirmed FROM identity.\"AspNetUsers\" WHERE email = '{invited}'",
                Ct));
        Assert.Equal(["Invited"], await TestDatabase.StringsAsync(owner, $"SELECT status FROM identity.tenant_memberships WHERE id = '{link.MembershipId}'", Ct));
    }

    private async Task<string> AdminAsync()
    {
        var admin = $"atomic-admin-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
        return admin;
    }

    private static async Task<long> CountAsync(NpgsqlConnection connection, string sql) =>
        await TestDatabase.CountAsync(connection, sql, Ct);
}
