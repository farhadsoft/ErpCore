using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.SharedKernel;

namespace ErpCore.IntegrationTests.Identity;

/// <summary>
/// The company display format through the API: the Admin saves and clears it, every member reads it, a member without
/// <c>identity.formats.manage</c> cannot change it, two companies never see each other's, anything outside the closed choices is
/// refused, and a company that never saved one reads null (the migration's column is nullable with no default).
/// </summary>
public sealed class DisplayFormatTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private const string Path = "/api/identity/company/display-format";

    private BffHarness _harness = null!;

    private TenantId _tenant;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"formats-{Guid.NewGuid():N}@example.com";
        _tenant = await _harness.SignUpAsync(admin);
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task The_admin_saves_a_format_reads_it_back_and_clears_it()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(_harness.Client, Format(",", " ", "dd.MM.yyyy"))).StatusCode);

        var saved = await FormatOfAsync(_harness.Client);
        Assert.Equal(",", saved.GetProperty("number").GetProperty("decimal").GetString());
        Assert.Equal(" ", saved.GetProperty("number").GetProperty("group").GetString());
        Assert.Equal("auto", saved.GetProperty("money").GetProperty("decimals").GetString());
        Assert.Equal("symbol", saved.GetProperty("money").GetProperty("currency").GetString());
        Assert.Equal("dd.MM.yyyy", saved.GetProperty("date").GetProperty("pattern").GetString());
        Assert.Equal(24, saved.GetProperty("date").GetProperty("hours").GetInt32());

        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(_harness.Client, """{"format":null}""")).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await FormatOfAsync(_harness.Client)).ValueKind);

        // Both changes are on the company's own trail.
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        var companyId = _tenant.Value.ToString();
        Assert.Equal(1, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM audit.entries WHERE entity_type = 'identity.company' AND entity_id = '{companyId}' AND tenant_id = '{companyId}' AND action = 'format_updated'", Ct));
        Assert.Equal(1, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM audit.entries WHERE entity_type = 'identity.company' AND entity_id = '{companyId}' AND tenant_id = '{companyId}' AND action = 'format_cleared'", Ct));
    }

    [Fact]
    public async Task A_company_that_never_saved_a_format_reads_null_and_its_row_is_null()
    {
        Assert.Equal(JsonValueKind.Null, (await FormatOfAsync(_harness.Client)).ValueKind);

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        Assert.Equal(
            ["jsonb|YES|"],
            await TestDatabase.StringsAsync(owner, "SELECT data_type || '|' || is_nullable || '|' || coalesce(column_default, '') FROM information_schema.columns WHERE table_schema = 'identity' AND table_name = 'tenants' AND column_name = 'display_format'", Ct));
        Assert.Equal(1, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM identity.tenants WHERE id = '{_tenant.Value}' AND display_format IS NULL", Ct));
    }

    [Fact]
    public async Task A_sales_member_reads_the_format_but_cannot_change_it()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(_harness.Client, Format(",", " ", "dd.MM.yyyy"))).StatusCode);
        var invited = $"formats-sales-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);
        await _harness.AcceptInvitationAsync(invited);
        var member = _harness.NewBrowser();
        await BffHarness.LoginAsync(member, invited);

        Assert.Equal("dd.MM.yyyy", (await FormatOfAsync(member)).GetProperty("date").GetProperty("pattern").GetString());

        var refused = await PutAsync(member, Format(".", ",", "yyyy-MM-dd"));
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("dd.MM.yyyy", (await FormatOfAsync(_harness.Client)).GetProperty("date").GetProperty("pattern").GetString());
    }

    [Fact]
    public async Task Two_companies_never_see_or_change_each_others_format()
    {
        var otherAdmin = $"formats-other-{Guid.NewGuid():N}@example.com";
        var other = await _harness.SignUpAsync(otherAdmin);
        await _harness.ConfirmAsync(otherAdmin);
        var otherBrowser = _harness.NewBrowser();
        await BffHarness.LoginAsync(otherBrowser, otherAdmin);

        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(_harness.Client, Format(",", " ", "dd.MM.yyyy"))).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await FormatOfAsync(otherBrowser)).ValueKind);
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(otherBrowser, Format(".", ",", "yyyy-MM-dd"))).StatusCode);

        // A body that names the other company is refused: the company is always the token's.
        var aimed = $$"""{"format":{{Format(".", "'", "MM/dd/yyyy")[10..^1]}},"companyId":"{{other.Value}}"}""";
        Assert.Equal(HttpStatusCode.BadRequest, (await PutAsync(_harness.Client, aimed)).StatusCode);

        Assert.Equal("dd.MM.yyyy", (await FormatOfAsync(_harness.Client)).GetProperty("date").GetProperty("pattern").GetString());
        Assert.Equal("yyyy-MM-dd", (await FormatOfAsync(otherBrowser)).GetProperty("date").GetProperty("pattern").GetString());
    }

    [Fact]
    public async Task A_document_outside_the_closed_choices_is_refused_and_nothing_is_saved()
    {
        string[] refused =
        [
            Format(",", ",", "dd.MM.yyyy"),
            Format(",", " ", "dd.MM.yyyy").Replace("\"decimals\":\"auto\"", "\"decimals\":5", StringComparison.Ordinal),
            Format(",", " ", "dd.MM.yyyy").Replace("\"negative\":\"minus\"", "\"negative\":\"red\"", StringComparison.Ordinal),
            Format(",", " ", "dd.MM.yyyy").Replace("\"version\":1,", "\"version\":1,\"label\":\"x\",", StringComparison.Ordinal),
            Format(",", " ", "dd.MMM.yyyy"),
            Format("comma", " ", "dd.MM.yyyy"),
            $$"""{"format":null}{{new string(' ', 1024)}}""",
        ];

        foreach (var body in refused)
        {
            var response = await PutAsync(_harness.Client, body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal("identity.display_format_invalid", problem.GetProperty("code").GetString());
        }

        Assert.Equal(JsonValueKind.Null, (await FormatOfAsync(_harness.Client)).ValueKind);
    }

    /// <summary>A full snapshot with these choices; the rest are the az preset's.</summary>
    internal static string Format(string decimalSeparator, string group, string pattern) =>
        "{\"format\":{\"version\":1,\"number\":{\"decimal\":" + JsonSerializer.Serialize(decimalSeparator) + ",\"group\":" + JsonSerializer.Serialize(group)
            + "},\"money\":{\"decimals\":\"auto\",\"currency\":\"symbol\",\"position\":\"after\",\"gap\":\"space\",\"negative\":\"minus\"},\"percent\":{\"gap\":\"none\"},\"date\":{\"pattern\":"
            + JsonSerializer.Serialize(pattern) + ",\"hours\":24}}}";

    /// <summary>The body as written, not re-serialized, so a test can send what a serializer never would.</summary>
    internal static async Task<HttpResponseMessage> PutAsync(HttpClient client, string body)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, Path)
        {
            Content = new StringContent(body, Encoding.UTF8, new MediaTypeHeaderValue("application/json")),
        };
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(client));
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static async Task<JsonElement> FormatOfAsync(HttpClient client)
    {
        var response = await client.GetAsync(Path, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("format");
    }
}
