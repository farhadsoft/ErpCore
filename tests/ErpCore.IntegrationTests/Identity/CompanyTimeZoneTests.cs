using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Identity;

/// <summary>
/// The company time zone through the API (GH #53): a company that set none has its country's, the Admin sets one of a closed list,
/// every member reads it with the company's today, the change is audited and never reaches another company. The permission itself is
/// held by <see cref="PermissionMatrixTests"/>.
/// </summary>
public sealed class CompanyTimeZoneTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string CalendarPath = "/api/identity/company/calendar";

    private const string ZonePath = "/api/identity/company/time-zone";

    // A New Year still to come: the sign-in cookie expires by this clock, and the test client reads that expiry by the real one.
    private static readonly int Year = DateTime.UtcNow.Year + 1;

    // 00:30 on 1 January in Baku; still 31 December in Warsaw and in UTC.
    private static readonly DateTimeOffset Now = new(Year, 12, 31, 20, 30, 0, TimeSpan.Zero);

    private static readonly string OldYear = $"{Year}-12-31";

    private static readonly string NewYear = $"{Year + 1}-01-01";

    private BffHarness _harness = null!;

    private TenantId _tenant;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres, now: Now);
        await _harness.InitializeAsync();
        (_tenant, var email) = await NewCompanyAsync("PL", "PLN");
        await _harness.LoginAsync(email);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_new_company_stores_no_zone_and_has_its_countrys()
    {
        Assert.Equal(("Europe/Warsaw", OldYear), await CalendarAsync(_harness.Client));
        Assert.Null(await StoredZoneAsync(_tenant));
    }

    [Theory]
    [InlineData("AZ", "AZN", "Asia/Baku", true)]
    [InlineData("FR", "EUR", "UTC", false)]
    public async Task The_default_follows_the_companys_country(string country, string currency, string zone, bool newYear)
    {
        var (_, email) = await NewCompanyAsync(country, currency);
        var browser = _harness.NewBrowser();
        await BffHarness.LoginAsync(browser, email);

        Assert.Equal((zone, newYear ? NewYear : OldYear), await CalendarAsync(browser));
    }

    [Fact]
    public async Task The_admin_sets_a_zone_the_change_is_audited_and_another_company_keeps_its_own()
    {
        var (other, otherEmail) = await NewCompanyAsync("PL", "PLN");
        var otherBrowser = _harness.NewBrowser();
        await BffHarness.LoginAsync(otherBrowser, otherEmail);

        Assert.Equal(HttpStatusCode.NoContent, (await _harness.PutJsonAsync(ZonePath, new { timeZone = "Asia/Baku" })).StatusCode);

        // The same instant, two companies, two dates.
        Assert.Equal(("Asia/Baku", NewYear), await CalendarAsync(_harness.Client));
        Assert.Equal(("Europe/Warsaw", OldYear), await CalendarAsync(otherBrowser));
        Assert.Equal("Asia/Baku", await StoredZoneAsync(_tenant));
        Assert.Null(await StoredZoneAsync(other));

        Assert.Equal(HttpStatusCode.NoContent, (await _harness.PutJsonAsync(ZonePath, new { timeZone = "UTC" })).StatusCode);

        await using var owner = await OwnerAsync();
        var changes = await TestDatabase.StringsAsync(
            owner,
            $"SELECT changes::text FROM audit.entries WHERE entity_type = 'identity.company' AND action = 'timezone_updated' AND tenant_id = '{_tenant.Value}' ORDER BY occurred_at, id",
            Ct);
        // The clock stands still, so the two rows are told apart by their values, not their order.
        Assert.Equal(
            [("Asia/Baku", "UTC"), ("Europe/Warsaw", "Asia/Baku")],
            changes.Select(ZoneChange).Order());
    }

    [Fact]
    public async Task A_zone_outside_the_list_is_refused_and_changes_nothing()
    {
        foreach (var body in new object[]
        {
            new { timeZone = "America/New_York" },
            new { timeZone = "asia/baku" },
            new { timeZone = "Azerbaijan Standard Time" },
            new { timeZone = "" },
            new { timeZone = (string?)null },
            new { },
        })
        {
            var refused = await _harness.PutJsonAsync(ZonePath, body);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("identity.time_zone_invalid", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        Assert.Null(await StoredZoneAsync(_tenant));
        await using var owner = await OwnerAsync();
        Assert.Equal(0, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM audit.entries WHERE action = 'timezone_updated' AND tenant_id = '{_tenant.Value}'", Ct));
    }

    [Fact]
    public async Task The_database_refuses_a_zone_outside_the_list_written_past_the_service()
    {
        await using var owner = await OwnerAsync();

        var refused = await Assert.ThrowsAsync<PostgresException>(() => TestDatabase.ExecuteAsync(
            owner,
            $"UPDATE identity.tenants SET time_zone = 'America/New_York' WHERE id = '{_tenant.Value}'",
            Ct));
        Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
    }

    private static (string? Old, string? New) ZoneChange(string changes)
    {
        using var json = JsonDocument.Parse(changes);
        var change = json.RootElement.EnumerateArray().Single(item => item.GetProperty("field").GetString() == "timeZone");
        return (change.GetProperty("old").GetString(), change.GetProperty("new").GetString());
    }

    private static async Task<(string? Zone, string? Today)> CalendarAsync(HttpClient client)
    {
        var calendar = await client.GetFromJsonAsync<JsonElement>(CalendarPath, Ct);
        return (calendar.GetProperty("timeZone").GetString(), calendar.GetProperty("today").GetString());
    }

    private async Task<(TenantId Tenant, string Email)> NewCompanyAsync(string country, string currency)
    {
        var email = $"zone-{Guid.NewGuid():N}@example.com";
        var tenant = await _harness.SignUpAsync(email, country: country, currency: currency);
        await _harness.ConfirmAsync(email);
        return (tenant, email);
    }

    private async Task<string?> StoredZoneAsync(TenantId tenant)
    {
        await using var owner = await OwnerAsync();
        return Assert.Single(await TestDatabase.StringsAsync(
            owner,
            $"SELECT coalesce(time_zone, '') FROM identity.tenants WHERE id = '{tenant.Value}'",
            Ct)) is { Length: > 0 } zone ? zone : null;
    }

    private Task<NpgsqlConnection> OwnerAsync() => TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
}
