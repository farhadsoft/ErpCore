using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using static ErpCore.IntegrationTests.Auth.LocationScopeSetup;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>Saving a member's lowest selling price and reading it as the Sales module does. Nothing checks a sale against it here.</summary>
public sealed class SellingLimitTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private static readonly string[] AdminRole = ["Admin"];

    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_limit_is_saved_changed_and_lifted_and_each_step_is_audited()
    {
        var admin = await CompanyAsync(_harness);
        var list = await PriceListAsync(admin, "wholesale");
        var membership = await MembershipAsync(admin, (await MemberAsync(_harness, admin, "Sales")).Email);
        await AssertLimitAsync(admin, membership, limited: false, null, null);

        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(admin, membership, list, "10.25")).StatusCode);
        await AssertLimitAsync(admin, membership, limited: true, list, 10.25m);

        // Without a list and a discount: the default list's own price.
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(admin, membership, null, null)).StatusCode);
        await AssertLimitAsync(admin, membership, limited: true, null, 0m);

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(admin, membership)).StatusCode);
        await AssertLimitAsync(admin, membership, limited: false, null, null);
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(admin, membership)).StatusCode);

        // Set, changed and removed: one row each, naming who did it and the values before and after.
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        var rows = await TestDatabase.StringsAsync(
            owner,
            $"SELECT (user_id IS NOT NULL)::text || ' ' || action || ' ' || changes::text FROM audit.entries WHERE entity_id = '{membership}' AND entity_type ILIKE '%selling%' ORDER BY occurred_at, id",
            Ct);
        Assert.Equal(3, rows.Count);
        Assert.All(rows, row => Assert.StartsWith("true ", row, StringComparison.Ordinal));
        Assert.Equal(3, rows.Select(row => row.Split(' ')[1]).Distinct().Count());
        Assert.All(rows.Take(2), row => Assert.Contains("10.25", row, StringComparison.Ordinal));
        Assert.All(rows.Take(2), row => Assert.Contains(list.ToString(), row, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("100", true)]
    [InlineData("100.01", false)]
    [InlineData("-0.01", false)]
    [InlineData("10.005", false)]
    [InlineData("ten", false)]
    public async Task A_discount_is_0_to_100_with_two_decimals(string percent, bool accepted)
    {
        var admin = await CompanyAsync(_harness);
        var membership = await MembershipAsync(admin, (await MemberAsync(_harness, admin, "Sales")).Email);

        var response = await PutAsync(admin, membership, null, percent);

        if (accepted)
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            return;
        }

        await AssertProblemAsync(HttpStatusCode.BadRequest, "identity.max_discount_invalid", response);
        await AssertLimitAsync(admin, membership, limited: false, null, null);
    }

    [Fact]
    public async Task The_cost_list_and_a_list_of_another_company_are_no_price_type()
    {
        var admin = await CompanyAsync(_harness);
        var membership = await MembershipAsync(admin, (await MemberAsync(_harness, admin, "Sales")).Email);
        var foreign = await PriceListAsync(await CompanyAsync(_harness), "sale");

        foreach (var list in new[] { await PriceListAsync(admin, "cost"), foreign, Guid.NewGuid() })
        {
            await AssertProblemAsync(HttpStatusCode.BadRequest, "identity.price_list_not_found", await PutAsync(admin, membership, list, "5"));
        }

        await AssertLimitAsync(admin, membership, limited: false, null, null);
    }

    [Fact]
    public async Task A_member_manager_changes_neither_their_own_limit_nor_that_of_a_higher_member()
    {
        var admin = await CompanyAsync(_harness);
        var manager = await MemberAsync(_harness, admin, "Sales");
        var seller = await MembershipAsync(admin, (await MemberAsync(_harness, admin, "Sales")).Email);
        var accountant = await MembershipAsync(admin, (await MemberAsync(_harness, admin, "Accountant")).Email);
        await GrantAsync(_harness, admin, manager.Email, [IdentityPermissions.MembersRead, IdentityPermissions.MembersManage], "Sales");
        var own = await MembershipAsync(admin, manager.Email);
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(admin, own, null, "5")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(admin, accountant, null, "5")).StatusCode);

        foreach (var (member, code) in new[]
                 {
                     (own, "identity.cannot_change_own_selling_limit"),
                     (accountant, "identity.cannot_manage_higher_member"),
                 })
        {
            await AssertProblemAsync(HttpStatusCode.Forbidden, code, await PutAsync(manager.Browser, member, null, "50"));
            await AssertProblemAsync(HttpStatusCode.Forbidden, code, await DeleteAsync(manager.Browser, member));
            await AssertLimitAsync(admin, member, limited: true, null, 5m);
        }

        // A member within the manager's own access.
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(manager.Browser, seller, null, "50")).StatusCode);
    }

    [Fact]
    public async Task A_member_with_full_access_gets_no_limit()
    {
        var admin = await CompanyAsync(_harness);
        var second = await MembershipAsync(admin, (await MemberAsync(_harness, admin, "Admin")).Email);

        await AssertProblemAsync(HttpStatusCode.Conflict, "identity.member_has_full_access", await PutAsync(admin, second, null, "5"));
    }

    [Fact]
    public async Task An_invited_member_can_be_limited_and_a_new_invitation_keeps_the_limit()
    {
        var admin = await CompanyAsync(_harness);
        var email = $"limit-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(admin, email, ["Sales"])).StatusCode);
        var membership = await MembershipAsync(admin, email);
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(admin, membership, null, "5")).StatusCode);

        var revoked = await BffHarness.PostJsonAsync(admin, $"/api/identity/members/{membership}/invitation/revoke", new { });
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        await AssertProblemAsync(HttpStatusCode.Conflict, "identity.invitation_revoked", await PutAsync(admin, membership, null, "6"));
        _harness.Clock.Advance(TimeSpan.FromHours(1));   // past the wait between two invitations to one address
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(admin, email, ["Sales"])).StatusCode);

        await AssertLimitAsync(admin, membership, limited: true, null, 5m);
    }

    [Fact]
    public async Task Another_company_reaches_neither_the_member_nor_their_limit()
    {
        var admin = await CompanyAsync(_harness);
        var membership = await MembershipAsync(admin, (await MemberAsync(_harness, admin, "Sales")).Email);
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(admin, membership, null, "5")).StatusCode);
        var other = await CompanyAsync(_harness);

        await AssertProblemAsync(HttpStatusCode.NotFound, "identity.member_not_found", await other.GetAsync(Path(membership), Ct));
        await AssertProblemAsync(HttpStatusCode.NotFound, "identity.member_not_found", await PutAsync(other, membership, null, "50"));
        await AssertProblemAsync(HttpStatusCode.NotFound, "identity.member_not_found", await DeleteAsync(other, membership));
        await AssertLimitAsync(admin, membership, limited: true, null, 5m);
    }

    [Fact]
    public async Task The_member_list_carries_each_limit_in_effect_with_the_name_of_its_list()
    {
        var admin = await CompanyAsync(_harness);
        var named = (await MemberAsync(_harness, admin, "Sales")).Email;
        var byDefault = (await MemberAsync(_harness, admin, "Sales")).Email;
        var unlimited = (await MemberAsync(_harness, admin, "Sales")).Email;
        var promoted = (await MemberAsync(_harness, admin, "Sales")).Email;
        var wholesale = await PriceListAsync(admin, "wholesale");
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(admin, await MembershipAsync(admin, named), wholesale, "10.25")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(admin, await MembershipAsync(admin, byDefault), null, null)).StatusCode);
        var full = await MembershipAsync(admin, promoted);
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(admin, full, null, "5")).StatusCode);
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await BffHarness.PutJsonAsync(admin, $"/api/identity/members/{full}/roles", new { roles = AdminRole })).StatusCode);

        // A reader of the member list who may not read the catalog still gets the names.
        var viewer = await MemberAsync(_harness, admin, "Sales");
        await GrantAsync(_harness, admin, viewer.Email, [IdentityPermissions.MembersRead]);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.Browser.GetAsync("/api/catalog/price-lists", Ct)).StatusCode);

        var lists = (await admin.GetFromJsonAsync<JsonElement>("/api/catalog/price-lists", Ct)).EnumerateArray().ToList();
        string NameOf(Func<JsonElement, bool> which) => lists.Single(which).GetProperty("name").GetString()!;
        var wholesaleName = NameOf(list => list.GetProperty("id").GetGuid() == wholesale);
        var defaultName = NameOf(list => list.GetProperty("isDefault").GetBoolean());
        Assert.NotEqual(wholesaleName, defaultName);

        var members = await ListedLimitsAsync(viewer.Browser);
        AssertListed(members[named], wholesale, wholesaleName, "10.25");
        AssertListed(members[byDefault], null, defaultName, "0.00");
        Assert.Equal(JsonValueKind.Null, members[unlimited].ValueKind);
        Assert.Equal(JsonValueKind.Null, members[promoted].ValueKind);

        // Another company's list reads none of these rows.
        var other = await ListedLimitsAsync(await CompanyAsync(_harness));
        Assert.DoesNotContain(named, other.Keys);
        Assert.All(other.Values, limit => Assert.Equal(JsonValueKind.Null, limit.ValueKind));

        // A list that is gone since the limit was saved has no name; the limit is still shown.
        var gone = Guid.NewGuid();
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct))
        {
            Assert.Equal(1, await TestDatabase.ExecuteAsync(
                owner,
                $"UPDATE identity.membership_selling_limits SET price_list_id = '{gone}' WHERE price_list_id = '{wholesale}'",
                Ct));
        }

        AssertListed((await ListedLimitsAsync(viewer.Browser))[named], gone, null, "10.25");
    }

    [Fact]
    public async Task The_contract_answers_the_limit_of_that_user_in_that_company_only()
    {
        var admin = await CompanyAsync(_harness);
        var otherAdmin = await CompanyAsync(_harness);
        var seller = await MemberAsync(_harness, admin, "Sales");
        var colleague = await MemberAsync(_harness, admin, "Sales");
        var membership = await MembershipAsync(admin, seller.Email);
        var list = await PriceListAsync(admin, "wholesale");
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(admin, membership, list, "10")).StatusCode);

        // The same person in a second company, with a limit of its own there that holds once they are a member.
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(otherAdmin, seller.Email, ["Sales"])).StatusCode);
        var second = await MembershipAsync(otherAdmin, seller.Email);
        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(otherAdmin, second, null, "20")).StatusCode);

        var (sellerId, tenant) = await UserAsync(membership);
        var (_, otherTenant) = await UserAsync(second);
        var (colleagueId, _) = await UserAsync(await MembershipAsync(admin, colleague.Email));

        Assert.Equal(new SellingLimit(list, 10m), await AskAsync(tenant, sellerId));
        Assert.Null(await AskAsync(otherTenant, sellerId));
        await AcceptOnInvitationsPageAsync(seller.Browser);
        Assert.Equal(new SellingLimit(null, 20m), await AskAsync(otherTenant, sellerId));
        Assert.Null(await AskAsync(tenant, colleagueId));
        Assert.Null(await AskAsync(otherTenant, colleagueId));
    }

    /// <summary>A person who already has a password accepts a second company on the signed-in invitations page.</summary>
    private static async Task AcceptOnInvitationsPageAsync(HttpClient browser)
    {
        var page = await browser.GetAsync("/Account/Invitations", Ct);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync(Ct);
        var accepted = await browser.PostAsync("/Account/Invitations", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["invitationId"] = BffHarness.HiddenValue(html, "invitationId"),
            ["__RequestVerificationToken"] = BffHarness.HiddenValue(html, "__RequestVerificationToken"),
        }), Ct);
        Assert.Contains("The invitation is accepted", await accepted.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    private async Task<SellingLimit?> AskAsync(TenantId tenant, Guid user)
    {
        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TenantContext>();
        context.UserId = user;
        context.Current = tenant;
        return await scope.ServiceProvider.GetRequiredService<ISellingLimitQuery>().ForUserAsync(user, Ct);
    }

    private async Task<(Guid User, TenantId Tenant)> UserAsync(Guid membership)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_harness.OwnerConnectionString, Ct);
        var row = Assert.Single(await TestDatabase.StringsAsync(
            owner,
            $"SELECT user_id::text || ' ' || tenant_id::text FROM identity.tenant_memberships WHERE id = '{membership}'",
            Ct)).Split(' ');
        return (Guid.Parse(row[0]), new TenantId(Guid.Parse(row[1])));
    }

    private static async Task<Guid> PriceListAsync(HttpClient admin, string kind)
    {
        var lists = await admin.GetFromJsonAsync<JsonElement>("/api/catalog/price-lists", Ct);
        return lists.EnumerateArray().Single(list => list.GetProperty("standardKind").GetString() == kind).GetProperty("id").GetGuid();
    }

    private static async Task<Dictionary<string, JsonElement>> ListedLimitsAsync(HttpClient browser) =>
        (await browser.GetFromJsonAsync<JsonElement>("/api/identity/members", Ct))
            .EnumerateArray()
            .ToDictionary(member => member.GetProperty("email").GetString()!, member => member.GetProperty("sellingLimit").Clone());

    private static void AssertListed(JsonElement limit, Guid? priceListId, string? name, string percent)
    {
        var id = limit.GetProperty("priceListId");
        Assert.Equal(priceListId, id.ValueKind == JsonValueKind.Null ? null : id.GetGuid());
        Assert.Equal(name, limit.GetProperty("priceListName").GetString());
        Assert.Equal(percent, limit.GetProperty("maxDiscountPercent").GetString());
    }

    private static string Path(Guid membership) => $"/api/identity/members/{membership}/selling-limit";

    private static Task<HttpResponseMessage> PutAsync(HttpClient browser, Guid membership, Guid? priceListId, string? maxDiscountPercent) =>
        BffHarness.PutJsonAsync(browser, Path(membership), new { priceListId, maxDiscountPercent });

    private static async Task<HttpResponseMessage> DeleteAsync(HttpClient browser, Guid membership)
    {
        var request = new HttpRequestMessage(HttpMethod.Delete, Path(membership));
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(browser));
        return await browser.SendAsync(request, Ct);
    }

    private static async Task AssertLimitAsync(HttpClient admin, Guid membership, bool limited, Guid? priceListId, decimal? percent)
    {
        var answer = await admin.GetFromJsonAsync<JsonElement>(Path(membership), Ct);
        Assert.Equal(limited, answer.GetProperty("limited").GetBoolean());
        var list = answer.GetProperty("priceListId");
        Assert.Equal(priceListId, list.ValueKind == JsonValueKind.Null ? null : list.GetGuid());
        var text = answer.GetProperty("maxDiscountPercent").GetString();
        Assert.Equal(percent, text is null ? null : decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture));
    }
}
