using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Modules.Identity.Infrastructure;
using Npgsql;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// The absolute session lifetime (GH #6, T78-08): a host session lives at most its company's lifetime from the moment the password
/// was entered, one day by default, however active it is; a company switch does not restart it; an administrator raises or lowers
/// it in company settings within 1 to 720 hours, and the change applies to that company's sessions at once and to no other company's.
/// When it ends, the row is deleted and the user signs in again with the password.
/// </summary>
public sealed partial class SessionStoreTests
{
    private const string LifetimePath = "/api/identity/company/session-lifetime";

    [Fact]
    public async Task A_session_ends_one_day_after_sign_in_however_often_it_refreshes_and_its_row_is_deleted()
    {
        var (email, login) = await SignedInAsync();
        var rowId = HostSessionCodec.Hash(SessionIdOf(LastCookie(login)));
        var (signedInAt, absoluteExpiresAt, _) = await SessionTimesAsync(rowId);
        Assert.Equal(signedInAt.AddHours(24), absoluteExpiresAt);

        for (var round = 1; round <= 3; round++)
        {
            _harness.Clock.Advance(TimeSpan.FromHours(7));
            var response = await _harness.Client.GetAsync("/bff/user", Ct);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"activity at {round * 7} h answered {(int) response.StatusCode}");
        }

        // At 21 h the sliding expiry would be 29 h; it stops at the absolute end.
        Assert.Equal(absoluteExpiresAt, (await SessionTimesAsync(rowId)).ExpiresAt);

        _harness.Clock.Advance(TimeSpan.FromHours(3).Add(TimeSpan.FromMinutes(1)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await _harness.Client.GetAsync("/bff/user", Ct)).StatusCode);
        Assert.Empty(await RowIdsAsync(email));
    }

    [Fact]
    public async Task A_company_switch_keeps_the_sign_in_time_so_it_never_restarts_the_lifetime()
    {
        var (email, login) = await SignedInAsync();
        var before = await SessionTimesAsync(HostSessionCodec.Hash(SessionIdOf(LastCookie(login))));
        var second = await AddMembershipAsync(email, "Lifetime Co");

        _harness.Clock.Advance(TimeSpan.FromHours(2));
        var switched = await _harness.SwitchAsync(second);
        Assert.Equal(HttpStatusCode.NoContent, switched.StatusCode);

        var after = await SessionTimesAsync(HostSessionCodec.Hash(SessionIdOf(LastCookie(switched))));
        Assert.Equal(before.SignedInAt, after.SignedInAt);
        Assert.Equal(before.SignedInAt.AddHours(24), after.AbsoluteExpiresAt);
    }

    [Fact]
    public async Task The_rows_expiry_is_the_truth_a_session_whose_ticket_is_still_valid_ends_when_the_column_says_so()
    {
        var (email, login) = await SignedInAsync();
        var rowId = HostSessionCodec.Hash(SessionIdOf(LastCookie(login)));

        await using (var owner = await OwnerAsync())
        {
            await using var command = new NpgsqlCommand("UPDATE identity.bff_sessions SET expires_at = @past WHERE id = @id", owner);
            command.Parameters.AddWithValue("past", _harness.Clock.UtcNow.AddMinutes(-1));
            command.Parameters.AddWithValue("id", rowId);
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await _harness.Client.GetAsync("/bff/user", Ct)).StatusCode);
        Assert.Empty(await RowIdsAsync(email));
    }

    [Fact]
    public async Task An_administrator_reads_and_sets_the_lifetime_within_one_hour_and_thirty_days_and_the_change_is_audited()
    {
        var (adminEmail, tenant) = await NewCompanyAsync("lifetime-admin");
        var admin = _harness.NewBrowser();
        await BffHarness.LoginAsync(admin, adminEmail);

        var read = await admin.GetFromJsonAsync<JsonElement>(LifetimePath, Ct);
        Assert.Equal(24, read.GetProperty("hours").GetInt32());
        Assert.Equal(1, read.GetProperty("minHours").GetInt32());
        Assert.Equal(720, read.GetProperty("maxHours").GetInt32());

        foreach (var body in new object[] { new { hours = 0 }, new { hours = 721 }, new { hours = -5 }, new { } })
        {
            var refused = await BffHarness.PutJsonAsync(admin, LifetimePath, body);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("identity.session_lifetime_invalid", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        Assert.Equal(24, (await admin.GetFromJsonAsync<JsonElement>(LifetimePath, Ct)).GetProperty("hours").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, (await BffHarness.PutJsonAsync(admin, LifetimePath, new { hours = 720 })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await BffHarness.PutJsonAsync(admin, LifetimePath, new { hours = 1 })).StatusCode);
        Assert.Equal(1, (await admin.GetFromJsonAsync<JsonElement>(LifetimePath, Ct)).GetProperty("hours").GetInt32());

        await using var owner = await OwnerAsync();
        var changes = await TestDatabase.StringsAsync(
            owner,
            $"SELECT changes::text FROM audit.entries WHERE entity_type = 'identity.company' AND action = 'lifetime_updated' AND tenant_id = '{tenant.Value}' ORDER BY occurred_at, id",
            Ct);
        Assert.Equal(2, changes.Count);
        Assert.Equal(("24", "720"), LifetimeChange(changes[0]));
        Assert.Equal(("720", "1"), LifetimeChange(changes[1]));
    }

    [Fact]
    public async Task The_database_refuses_a_lifetime_outside_one_hour_and_thirty_days_written_past_the_service()
    {
        var (_, tenant) = await NewCompanyAsync("lifetime-check");
        await using var owner = await OwnerAsync();

        foreach (var hours in new[] { 0, 721 })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(
                owner,
                $"UPDATE identity.tenants SET session_lifetime_hours = {hours} WHERE id = '{tenant.Value}'",
                Ct));
            Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
        }
    }

    [Fact]
    public async Task Lowering_the_lifetime_ends_this_companys_older_sessions_and_leaves_another_companys_alone()
    {
        var (adminEmail, _) = await NewCompanyAsync("lifetime-low");
        var admin = _harness.NewBrowser();
        await BffHarness.LoginAsync(admin, adminEmail);
        var (otherEmail, _) = await NewCompanyAsync("lifetime-other");
        var other = _harness.NewBrowser();
        await BffHarness.LoginAsync(other, otherEmail);
        var otherBefore = await SessionTimesOfAsync(otherEmail);

        Assert.Equal(HttpStatusCode.NoContent, (await BffHarness.PutJsonAsync(admin, LifetimePath, new { hours = 1 })).StatusCode);

        var lowered = await SessionTimesOfAsync(adminEmail);
        Assert.Equal(lowered.SignedInAt.AddHours(1), lowered.AbsoluteExpiresAt);
        Assert.Equal(lowered.AbsoluteExpiresAt, lowered.ExpiresAt);
        Assert.Equal(otherBefore, await SessionTimesOfAsync(otherEmail));

        _harness.Clock.Advance(TimeSpan.FromMinutes(61));
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync("/bff/user", Ct)).StatusCode);
        Assert.Empty(await RowIdsAsync(adminEmail));
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync("/bff/user", Ct)).StatusCode);
    }

    [Fact]
    public async Task Raising_the_lifetime_lets_an_active_session_live_past_one_day()
    {
        var (adminEmail, _) = await NewCompanyAsync("lifetime-high");
        var admin = _harness.NewBrowser();
        await BffHarness.LoginAsync(admin, adminEmail);

        Assert.Equal(HttpStatusCode.NoContent, (await BffHarness.PutJsonAsync(admin, LifetimePath, new { hours = 48 })).StatusCode);
        var raised = await SessionTimesOfAsync(adminEmail);
        Assert.Equal(raised.SignedInAt.AddHours(48), raised.AbsoluteExpiresAt);

        for (var round = 1; round <= 4; round++)
        {
            _harness.Clock.Advance(TimeSpan.FromHours(7));
            var response = await admin.GetAsync("/bff/user", Ct);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"activity at {round * 7} h answered {(int) response.StatusCode}");
        }
    }

    private static (string? Old, string? New) LifetimeChange(string changes)
    {
        using var json = JsonDocument.Parse(changes);
        var change = json.RootElement.EnumerateArray().Single(item => item.GetProperty("field").GetString() == "sessionLifetimeHours");
        return (change.GetProperty("old").GetString(), change.GetProperty("new").GetString());
    }

    private async Task<(DateTimeOffset SignedInAt, DateTimeOffset AbsoluteExpiresAt, DateTimeOffset ExpiresAt)> SessionTimesAsync(string rowId)
    {
        await using var owner = await OwnerAsync();
        await using var command = new NpgsqlCommand(
            "SELECT signed_in_at, absolute_expires_at, expires_at FROM identity.bff_sessions WHERE id = @id",
            owner);
        command.Parameters.AddWithValue("id", rowId);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct), $"no session row {rowId}");
        return (
            reader.GetFieldValue<DateTimeOffset>(0),
            reader.GetFieldValue<DateTimeOffset>(1),
            reader.GetFieldValue<DateTimeOffset>(2));
    }

    /// <summary>The times of the user's one session row.</summary>
    private async Task<(DateTimeOffset SignedInAt, DateTimeOffset AbsoluteExpiresAt, DateTimeOffset ExpiresAt)> SessionTimesOfAsync(string email) =>
        await SessionTimesAsync(Assert.Single(await RowIdsAsync(email)));
}
