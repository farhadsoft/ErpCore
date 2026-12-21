using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>
/// The product tree and the article, through the API. A cycle, a sixth level and deleting a non-empty group are refused;
/// existing products have no group; browsing a group shows its subgroups' products and combines with the search; another company sees
/// none of the groups and cannot use their ids.
/// </summary>
public sealed class ProductGroupTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"groups-{Guid.NewGuid():N}@example.com";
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

        var sixth = await _harness.PostJsonAsync("/api/catalog/product-groups", new { name = "Level 6", parentId = chain[4] });
        await AssertProblemAsync(sixth, HttpStatusCode.UnprocessableEntity, "catalog.group_too_deep");

        var cycle = await _harness.PostJsonAsync($"/api/catalog/product-groups/{chain[0]}/move", new { parentId = chain[3], version = 1 });
        await AssertProblemAsync(cycle, HttpStatusCode.UnprocessableEntity, "catalog.group_cycle");

        // Level 2's subtree spans four levels; under a level-2 group it would reach level 6.
        var side = await CreateGroupAsync("Side", null);
        var sideChild = await CreateGroupAsync("Side child", side);
        var deep = await _harness.PostJsonAsync($"/api/catalog/product-groups/{chain[1]}/move", new { parentId = sideChild, version = 1 });
        await AssertProblemAsync(deep, HttpStatusCode.UnprocessableEntity, "catalog.group_too_deep");

        var top = await _harness.PostJsonAsync($"/api/catalog/product-groups/{chain[1]}/move", new { parentId = (Guid?)null, version = 1 });
        Assert.Equal(HttpStatusCode.OK, top.StatusCode);
        var groups = await GroupsAsync();
        Assert.Null(groups.Single(group => group.GetProperty("id").GetGuid() == chain[1]).GetProperty("parentId").GetString());
    }

    [Fact]
    public async Task A_group_is_deleted_only_when_empty()
    {
        var drinks = await CreateGroupAsync("Drinks", null);
        var soft = await CreateGroupAsync("Soft", drinks);
        var product = await CreateProductAsync("COLA-1", "Cola", article: null, group: soft);
        Assert.Equal(HttpStatusCode.NoContent, (await _harness.PostJsonAsync($"/api/catalog/products/{product}/mark-for-deletion", new { })).StatusCode);

        await AssertProblemAsync(await DeleteAsync($"/api/catalog/product-groups/{drinks}"), HttpStatusCode.Conflict, "catalog.group_not_empty");
        await AssertProblemAsync(await DeleteAsync($"/api/catalog/product-groups/{soft}"), HttpStatusCode.Conflict, "catalog.group_not_empty");

        var out_ = await _harness.PostJsonAsync("/api/catalog/product-groups/assign", new { productIds = new[] { product }, groupId = (Guid?)null });
        Assert.Equal(HttpStatusCode.OK, out_.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync($"/api/catalog/product-groups/{soft}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync($"/api/catalog/product-groups/{drinks}")).StatusCode);
        Assert.Empty(await GroupsAsync());
    }

    [Fact]
    public async Task A_product_has_no_group_until_given_one_and_a_form_without_the_field_keeps_it()
    {
        var plain = await CreateProductAsync("P-1", "Plain", article: null, group: null);
        var record = await ReadAsync(plain);
        Assert.False(record.GetProperty("data").TryGetProperty("group", out _));
        Assert.False(record.GetProperty("data").TryGetProperty("article", out _));

        var tools = await CreateGroupAsync("Tools", null);
        var assigned = await _harness.PostJsonAsync("/api/catalog/product-groups/assign", new { productIds = new[] { plain }, groupId = tools });
        Assert.Equal(1, (await assigned.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("moved").GetInt32());

        // The product form does not show the hidden group field and sends no "group": saving it keeps the group.
        var saved = await _harness.PutJsonAsync(
            $"/api/metadata/records/product/{plain}",
            new { version = 2, data = Data("P-1", "Plain renamed", "ART-9", group: null, sendGroup: false) });
        Assert.True(saved.StatusCode == HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(Ct));
        var after = (await ReadAsync(plain)).GetProperty("data");
        Assert.Equal(tools.ToString(), after.GetProperty("group").GetString());
        Assert.Equal("ART-9", after.GetProperty("article").GetString());
    }

    [Fact]
    public async Task Browsing_a_group_shows_its_subgroups_products_and_combines_with_search()
    {
        var drinks = await CreateGroupAsync("Drinks", null);
        var soft = await CreateGroupAsync("Soft", drinks);
        var food = await CreateGroupAsync("Food", null);
        var cola = await CreateProductAsync("D-1", "Cola", "VEND-77", soft);
        var water = await CreateProductAsync("D-2", "Water", null, drinks);
        var bread = await CreateProductAsync("F-1", "Bread", "VEND-78", food);
        var loose = await CreateProductAsync("L-1", "Loose", null, null);

        Assert.Equal(new HashSet<Guid> { cola, water }, (await IdsAsync(Group(drinks))).ToHashSet());
        Assert.Equal([cola], await IdsAsync(Group(soft)));
        Assert.Equal(new HashSet<Guid> { cola, water, bread, loose }, (await IdsAsync("/api/metadata/records/product")).ToHashSet());

        // The article is searchable, and the search and the group combine.
        Assert.Equal(new HashSet<Guid> { cola, bread }, (await IdsAsync("/api/metadata/records/product?q=vend-7")).ToHashSet());
        Assert.Equal([cola], await IdsAsync(Group(drinks) + "&q=vend-7"));

        // A group id is never matched by the free-text search.
        Assert.Empty(await IdsAsync($"/api/metadata/records/product?q={drinks.ToString()[..8]}"));
    }

    [Fact]
    public async Task Another_company_sees_none_of_the_groups_and_cannot_use_their_ids()
    {
        var drinks = await CreateGroupAsync("Drinks", null);
        await CreateProductAsync("D-1", "Cola", null, drinks);

        var other = $"groups-other-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(other, "Globex");
        await _harness.ConfirmAsync(other);
        using var browser = _harness.NewBrowser();
        await BffHarness.LoginAsync(browser, other);

        var seen = await browser.GetFromJsonAsync<JsonElement>("/api/catalog/product-groups", Ct);
        Assert.Empty(seen.EnumerateArray());
        var browsed = await browser.GetFromJsonAsync<JsonElement>(Group(drinks), Ct);
        Assert.Empty(browsed.GetProperty("items").EnumerateArray());

        var child = await BffHarness.PostJsonAsync(browser, "/api/catalog/product-groups", new { name = "Sneaky", parentId = drinks });
        await AssertProblemAsync(child, HttpStatusCode.NotFound, "catalog.group_not_found");

        var product = await BffHarness.PostJsonAsync(
            browser,
            "/api/metadata/records/product",
            new { data = Data("G-1", "Globex product", null, drinks, sendGroup: true) });
        await AssertProblemAsync(product, HttpStatusCode.BadRequest, "catalog.group_not_found");

        var renamed = await BffHarness.PutJsonAsync(browser, $"/api/catalog/product-groups/{drinks}", new { name = "Mine", version = 1 });
        Assert.Equal(HttpStatusCode.NotFound, renamed.StatusCode);
    }

    [Fact]
    public async Task An_empty_assignment_from_a_writer_is_refused_with_the_code_the_web_probes_for()
    {
        // The group panel posts {} here and shows its write buttons only when this exact code comes back.
        var response = await _harness.PostJsonAsync("/api/catalog/product-groups/assign", new { });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "catalog.group_assignment_invalid");
    }

    private static string Group(Guid id) =>
        "/api/metadata/records/product?where="
        + Uri.EscapeDataString(JsonSerializer.Serialize(new[] { new { field = "group", op = "eq", value = id.ToString() } }));

    private async Task<Guid> CreateGroupAsync(string name, Guid? parentId)
    {
        var response = await _harness.PostJsonAsync("/api/catalog/product-groups", new { name, parentId });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<Guid> CreateProductAsync(string code, string name, string? article, Guid? group)
    {
        var response = await _harness.PostJsonAsync(
            "/api/metadata/records/product",
            new { data = Data(code, name, article, group, sendGroup: group is not null) });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private Task<JsonElement> ReadAsync(Guid id) =>
        _harness.Client.GetFromJsonAsync<JsonElement>($"/api/metadata/records/product/{id}", Ct);

    private async Task<List<JsonElement>> GroupsAsync() =>
        [.. (await _harness.Client.GetFromJsonAsync<JsonElement>("/api/catalog/product-groups", Ct)).EnumerateArray()];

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

    private static Dictionary<string, object?> Data(string code, string name, string? article, Guid? group, bool sendGroup)
    {
        var data = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["name"] = name,
            ["kind"] = "goods",
            ["unit"] = "C62",
            ["vatRate"] = "23",
        };
        if (article is not null)
        {
            data["article"] = article;
        }

        if (sendGroup)
        {
            data["group"] = group?.ToString();
        }

        return data;
    }
}
