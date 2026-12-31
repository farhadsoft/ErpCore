using System.Globalization;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>ERPCO-931: what the acting member may hand out with an invitation is read under the company lock.</summary>
public sealed class InviteUnderLockTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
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
    public async Task A_role_taken_away_while_the_invitation_waits_is_not_handed_out()
    {
        var admin = $"admin-{Guid.NewGuid():N}@example.com";
        var invited = $"invited-{Guid.NewGuid():N}@example.com";
        var tenant = await _harness.SignUpAsync(admin);
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
        var sent = _harness.Emails.Messages.Count;

        // Another change of the company is being saved: it holds the company lock and takes the administrator's roles away.
        await using var holder = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        await using var transaction = await holder.BeginTransactionAsync(Ct);
        await TestDatabase.StringsAsync(
            holder,
            $"SELECT 'held' FROM pg_advisory_xact_lock(hashtextextended('company-row:' || '{tenant.Value}', 0))",
            Ct);

        var invitation = _harness.InviteAsync(invited, ["Admin"]);
        await using var observer = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        var pid = holder.ProcessID.ToString(CultureInfo.InvariantCulture);
        await Eventually.UntilAsync(
            async ct =>
            {
                Assert.False(invitation.IsCompleted, "The invitation did not wait for the company lock.");
                return await TestDatabase.StringsAsync(
                    observer,
                    $"SELECT pid::text FROM pg_stat_activity WHERE datname = current_database() AND {pid} = ANY(pg_blocking_pids(pid))",
                    ct);
            },
            waiting => waiting.Count > 0,
            "the invitation waiting for the company lock",
            Ct);
        var taken = await TestDatabase.StringsAsync(
            holder,
            $"DELETE FROM identity.membership_roles WHERE tenant_id = '{tenant.Value}' RETURNING membership_id::text",
            Ct);
        Assert.NotEmpty(taken);
        await transaction.CommitAsync(Ct);

        var response = await invitation.WaitAsync(TestTimeouts.Default, Ct);

        Assert.Contains("identity.cannot_grant_unheld_permission", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(sent, _harness.Emails.Messages.Count);
    }
}
