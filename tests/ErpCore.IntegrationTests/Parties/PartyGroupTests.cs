using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Parties;

/// <summary>
/// The counterparty tree, through the API. One tree serves both lists: a party that is customer and supplier shows in both
/// under the same group. A cycle, a sixth level and deleting a non-empty group are refused; existing parties have no group; browsing a
/// group shows its subgroups' parties and combines with the search; another company sees none of the groups and cannot use their ids.
/// </summary>
public sealed class PartyGroupTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"party-groups-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_cycle_and_a_sixth_level_are_refused()
    {
        var chain = new List<Guid>();
        Guid? parent = null;
        for (var level = 1; level <= 5; level++)
        {
            var created = await CreateGroupAsync($"Level {level}", parent);
            chain.Add(created);
            parent = created;
        }

        var sixth = await _harness.PostJsonAsync("/api/parties/groups", new { name = "Level 6", parentId = chain[4] });
        await AssertProblemAsync(sixth, HttpStatusCode.UnprocessableEntity, "parties.group_too_deep");

        var cycle = await _harness.PostJsonAsync($"/api/parties/groups/{chain[0]}/move", new { parentId = chain[3], version = 1 });
        await AssertProblemAsync(cycle, HttpStatusCode.UnprocessableEntity, "parties.group_cycle");

        // Level 2's subtree spans four levels; under a level-2 group it would reach level 6.
        var side = await CreateGroupAsync("Side", null);
        var sideChild = await CreateGroupAsync("Side child", side);
        var deep = await _harness.PostJsonAsync($"/api/parties/groups/{chain[1]}/move", new { parentId = sideChild, version = 1 });
        await AssertProblemAsync(deep, HttpStatusCode.UnprocessableEntity, "parties.group_too_deep");

        var top = await _harness.PostJsonAsync($"/api/parties/groups/{chain[1]}/move", new { parentId = (Guid?)null, version = 1 });
        Assert.Equal(HttpStatusCode.OK, top.StatusCode);
    }

    [Fact]
    public async Task A_group_is_deleted_only_when_empty_counting_inactive_parties()
    {
        var buyers = await CreateGroupAsync("Buyers", null);
        var retail = await CreateGroupAsync("Retail", buyers);
        var party = await CreateAsync("customer", "Kiosk", retail);
        var stored = await ReadAsync("customer", party);
        var archived = await _harness.PutJsonAsync(
            $"/api/metadata/records/customer/{party}",
            new { version = stored.GetProperty("version").GetInt32(), data = new { name = "Kiosk", country = "PL", isActive = false } });
        Assert.True(archived.StatusCode == HttpStatusCode.OK, await archived.Content.ReadAsStringAsync(Ct));

        await AssertProblemAsync(await DeleteAsync($"/api/parties/groups/{buyers}"), HttpStatusCode.Conflict, "parties.group_not_empty");
        await AssertProblemAsync(await DeleteAsync($"/api/parties/groups/{retail}"), HttpStatusCode.Conflict, "parties.group_not_empty");

        var out_ = await _harness.PostJsonAsync("/api/parties/groups/assign", new { partyIds = new[] { party }, groupId = (Guid?)null });
        Assert.Equal(HttpStatusCode.OK, out_.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync($"/api/parties/groups/{retail}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync($"/api/parties/groups/{buyers}")).StatusCode);
        Assert.Empty((await _harness.Client.GetFromJsonAsync<JsonElement>("/api/parties/groups", Ct)).EnumerateArray());
    }

    [Fact]
    public async Task A_customer_and_supplier_shows_in_both_lists_under_the_same_group_and_a_form_without_the_field_keeps_it()
    {
        var plain = await CreateAsync("customer", "Plain", null);
        Assert.False((await ReadAsync("customer", plain)).GetProperty("data").TryGetProperty("group", out _));

        var wholesale = await CreateGroupAsync("Wholesale", null);
        var both = await CreateAsync("customer", "Both Ltd", wholesale);
        Assert.Equal(HttpStatusCode.OK, (await _harness.PostJsonAsync($"/api/parties/{both}/roles", new { role = "supplier" })).StatusCode);

        Assert.Equal([both], await IdsAsync(Group("customer", wholesale)));
        Assert.Equal([both], await IdsAsync(Group("supplier", wholesale)));
        Assert.Equal(wholesale.ToString(), (await ReadAsync("supplier", both)).GetProperty("data").GetProperty("group").GetString());

        // The supplier form does not send the hidden field: the group stays, in both lists.
        var stored = await ReadAsync("supplier", both);
        var saved = await _harness.PutJsonAsync(
            $"/api/metadata/records/supplier/{both}",
            new { version = stored.GetProperty("version").GetInt32(), data = new { name = "Both Ltd", country = "PL" } });
        Assert.True(saved.StatusCode == HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(Ct));
        Assert.Equal([both], await IdsAsync(Group("customer", wholesale)));
    }

    [Fact]
    public async Task Browsing_a_group_includes_its_subgroups_and_combines_with_the_search_and_the_role()
    {
        var buyers = await CreateGroupAsync("Buyers", null);
        var retail = await CreateGroupAsync("Retail", buyers);
        var top = await CreateAsync("customer", "Alpha Trade", buyers);
        var deep = await CreateAsync("customer", "Beta Trade", retail);
        var elsewhere = await CreateAsync("customer", "Gamma Trade", null);
        var supplierOnly = await CreateAsync("supplier", "Alpha Supply", buyers);

        Assert.Equal(new HashSet<Guid> { top, deep }, (await IdsAsync(Group("customer", buyers))).ToHashSet());
        Assert.Equal([deep], await IdsAsync(Group("customer", retail)));
        Assert.Equal([supplierOnly], await IdsAsync(Group("supplier", buyers)));
        Assert.Equal([top], await IdsAsync(Group("customer", buyers) + "&q=alpha"));
        Assert.Contains(elsewhere, await IdsAsync("/api/metadata/records/customer?q=trade"));

        // A group id is never matched by the free-text search.
        Assert.Empty(await IdsAsync($"/api/metadata/records/customer?q={buyers.ToString()[..8]}"));
    }

    [Fact]
    public async Task Another_company_sees_none_of_the_groups_and_cannot_use_their_ids()
    {
        var buyers = await CreateGroupAsync("Buyers", null);
        await CreateAsync("customer", "Kiosk", buyers);

        var other = $"party-groups-other-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(other, "Globex");
        await _harness.ConfirmAsync(other);
        using var browser = _harness.NewBrowser();
        await BffHarness.LoginAsync(browser, other);

        var seen = await browser.GetFromJsonAsync<JsonElement>("/api/parties/groups", Ct);
        Assert.Empty(seen.EnumerateArray());
        var browsed = await browser.GetFromJsonAsync<JsonElement>(Group("customer", buyers), Ct);
        Assert.Empty(browsed.GetProperty("items").EnumerateArray());

        var child = await BffHarness.PostJsonAsync(browser, "/api/parties/groups", new { name = "Sneaky", parentId = buyers });
        await AssertProblemAsync(child, HttpStatusCode.NotFound, "parties.group_not_found");

        var party = await BffHarness.PostJsonAsync(
            browser,
            "/api/metadata/records/customer",
            new { data = new Dictionary<string, object?> { ["name"] = "Globex buyer", ["country"] = "PL", ["group"] = buyers.ToString() } });
        await AssertProblemAsync(party, HttpStatusCode.BadRequest, "parties.group_not_found");

        var renamed = await BffHarness.PutJsonAsync(browser, $"/api/parties/groups/{buyers}", new { name = "Mine", version = 1 });
        Assert.Equal(HttpStatusCode.NotFound, renamed.StatusCode);
    }

    [Fact]
    public async Task An_empty_assignment_from_a_writer_is_refused_with_the_code_the_web_probes_for()
    {
        // The group panel posts {} here and shows its write buttons only when this exact code comes back.
        var response = await _harness.PostJsonAsync("/api/parties/groups/assign", new { });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "parties.group_assignment_invalid");
    }

    private static string Group(string entity, Guid id) =>
        $"/api/metadata/records/{entity}?where="
        + Uri.EscapeDataString(JsonSerializer.Serialize(new[] { new { field = "group", op = "eq", value = id.ToString() } }));

    private async Task<Guid> CreateGroupAsync(string name, Guid? parentId)
    {
        var response = await _harness.PostJsonAsync("/api/parties/groups", new { name, parentId });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<Guid> CreateAsync(string entity, string name, Guid? group)
    {
        var data = new Dictionary<string, object?> { ["name"] = name, ["country"] = "PL" };
        if (group is not null)
        {
            data["group"] = group.ToString();
        }

        var response = await _harness.PostJsonAsync($"/api/metadata/records/{entity}", new { data });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private Task<JsonElement> ReadAsync(string entity, Guid id) =>
        _harness.Client.GetFromJsonAsync<JsonElement>($"/api/metadata/records/{entity}/{id}", Ct);

    private async Task<List<Guid>> IdsAsync(string path) =>
        [.. (await _harness.Client.GetFromJsonAsync<JsonElement>(path, Ct)).GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("id").GetGuid())];

    private async Task<HttpResponseMessage> DeleteAsync(string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Delete, path);
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(_harness.Client));
        return await _harness.Client.SendAsync(request, Ct);
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == status, $"{response.StatusCode}: {body}");
        Assert.Contains(code, body, StringComparison.Ordinal);
    }
}
