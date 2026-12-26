using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Metadata;

/// <summary>The group column of a product file: a path of names, whose missing groups the load makes.</summary>
public sealed partial class RecordImportTests
{
    private const string GroupedProducts =
        "Kod,Ad,Qrup\nG-1,Kabel,Divar kağızı / 0.53 x 10 m\nG-2,Rulon,divar KAĞIZI / 1/2\nG-3,Yapışqan,Divar kağızı\nG-4,Qrupsuz,\n";

    [Fact]
    public async Task A_check_names_the_groups_it_would_make_and_makes_none()
    {
        var browser = await host.CompanyAsync();

        var preview = await ImportTestHost.ImportAsync(browser, "product", GroupedProducts, apply: false);

        Assert.True(preview.Status == 200, preview.Body);
        Assert.Equal(["new", "new", "new", "new"], preview.Outcomes);
        Assert.Equal(["Divar kağızı", "Divar kağızı / 0.53 x 10 m", "Divar kağızı / 1/2"], NewGroups(preview));
        Assert.Empty(await GroupsAsync(browser));
        Assert.Empty(await ImportTestHost.NamesAsync(browser, "product"));
    }

    [Fact]
    public async Task A_load_makes_each_group_once_and_puts_the_new_products_in_them()
    {
        var browser = await host.CompanyAsync();

        var applied = await ImportTestHost.ImportAsync(browser, "product", GroupedProducts, apply: true);

        Assert.True(applied.Status == 200, applied.Body);
        Assert.Equal(["created", "created", "created", "created"], applied.Outcomes);
        Assert.Equal(["Divar kağızı", "Divar kağızı / 0.53 x 10 m", "Divar kağızı / 1/2"], NewGroups(applied));
        Assert.Equal(["Divar kağızı:1", "Divar kağızı / 0.53 x 10 m:1", "Divar kağızı / 1/2:1"], await GroupsAsync(browser));

        var again = await ImportTestHost.ImportAsync(browser, "product", GroupedProducts, apply: true);

        Assert.Equal(["skipped", "skipped", "skipped", "skipped"], again.Outcomes);
        Assert.Empty(NewGroups(again));
        Assert.Equal(3, (await GroupsAsync(browser)).Count);
    }

    /// <summary>A group made by hand is found whatever the case of the file's letters, İ and ı included.</summary>
    [Fact]
    public async Task A_group_the_company_has_is_used_and_a_product_it_has_is_left_where_it_is()
    {
        var browser = await host.CompanyAsync();
        var top = await CreateGroupAsync(browser, "İşıq", parent: null);
        await ImportTestHost.ImportAsync(browser, "product", "Kod,Ad\nG-1,Lampa\n", apply: true);

        var applied = await ImportTestHost.ImportAsync(
            browser, "product", "Kod,Ad,Qrup\nG-1,Lampa,Başqa\nG-2,Fənər,ışıq\n", apply: true);

        Assert.True(applied.Status == 200, applied.Body);
        Assert.Equal(["skipped", "created"], applied.Outcomes);
        Assert.Empty(NewGroups(applied));
        Assert.Equal(["İşıq:1"], await GroupsAsync(browser));
        var records = await ImportTestHost.RecordsAsync(browser, "product");
        var placed = records.Where(record => record.GetProperty("data").TryGetProperty("group", out _)).ToList();
        Assert.Equal("G-2", Assert.Single(placed).GetProperty("data").GetProperty("code").GetString());
        Assert.Equal(top, placed[0].GetProperty("data").GetProperty("group").GetString());
    }

    [Fact]
    public async Task Another_companys_groups_are_not_used()
    {
        var other = await host.CompanyAsync();
        await ImportTestHost.ImportAsync(other, "product", GroupedProducts, apply: true);
        var browser = await host.CompanyAsync();

        var applied = await ImportTestHost.ImportAsync(browser, "product", GroupedProducts, apply: true);

        Assert.True(applied.Status == 200, applied.Body);
        Assert.Equal(3, NewGroups(applied).Count);
        Assert.Equal(["Divar kağızı:1", "Divar kağızı / 0.53 x 10 m:1", "Divar kağızı / 1/2:1"], await GroupsAsync(browser));
        Assert.Equal(["Divar kağızı:1", "Divar kağızı / 0.53 x 10 m:1", "Divar kağızı / 1/2:1"], await GroupsAsync(other));
    }

    [Fact]
    public async Task A_path_that_says_no_one_group_refuses_its_row_and_nothing_is_made()
    {
        var browser = await host.CompanyAsync();
        await CreateGroupAsync(browser, "Boya", parent: null);
        await CreateGroupAsync(browser, "BOYA", parent: null);
        var file = "Kod,Ad,Qrup\n"
            + "G-1,Bir,Boya / Ağ\n"
            + "G-2,İki,A / B / C / D / E / F\n"
            + $"G-3,Üç,Yeni / {new string('x', 201)}\n"
            + "G-4,Dörd,Yeni /  / Alt\n"
            + "G-5,Beş,A / B / C / D / E\n"
            + "G-6,Altı,Yeni / \n"
            + "G-7,Yeddi,/ Alt\n";

        var preview = await ImportTestHost.ImportAsync(browser, "product", file, apply: false);
        var applied = await ImportTestHost.ImportAsync(browser, "product", file, apply: true);

        Assert.True(preview.Status == 200, preview.Body);
        Assert.Equal(["invalid", "invalid", "invalid", "invalid", "new", "invalid", "invalid"], preview.Outcomes);
        Assert.Equal(["group:catalog.group_ambiguous"], preview.Errors(0));
        Assert.Equal(["group:catalog.group_too_deep"], preview.Errors(1));
        Assert.Equal(["group:catalog.group_name_invalid"], preview.Errors(2));
        Assert.Equal(["group:catalog.group_name_invalid"], preview.Errors(3));
        // A separator at either end of the path is an empty name too.
        Assert.Equal(["group:catalog.group_name_invalid"], preview.Errors(5));
        Assert.Equal(["group:catalog.group_name_invalid"], preview.Errors(6));
        Assert.Equal(3, preview.Rows[0].GetProperty("errors")[0].GetProperty("column").GetInt32());

        // Only the good row's groups are named: a refused path makes none of its names.
        Assert.Equal(["A", "A / B", "A / B / C", "A / B / C / D", "A / B / C / D / E"], NewGroups(preview));
        Assert.Equal((422, "metadata.import_rows_invalid"), (applied.Status, applied.Code));
        Assert.Equal(["BOYA:0", "Boya:0"], (await GroupsAsync(browser)).Order(StringComparer.Ordinal));
        Assert.Empty(await ImportTestHost.NamesAsync(browser, "product"));
    }

    /// <summary>A second group of the name appears after the file was checked: the row fails, and the others are saved.</summary>
    [Fact]
    public async Task A_tree_that_changes_while_the_file_loads_fails_only_the_rows_it_leaves_unclear()
    {
        var browser = await host.CompanyAsync();
        await CreateGroupAsync(browser, "Boya", parent: null);
        host.BeforeFolders = () => CreateGroupAsync(browser, "boya", parent: null);

        var applied = await ImportTestHost.ImportAsync(browser, "product", "Kod,Ad,Qrup\nG-1,Bir,Boya\nG-2,İki,Lak\n", apply: true);

        Assert.True(applied.Status == 200, applied.Body);
        Assert.Equal(["failed", "created"], applied.Outcomes);
        Assert.Equal(["group:catalog.group_ambiguous"], applied.Errors(0));
        Assert.Equal(["Lak"], NewGroups(applied));
        Assert.Equal(["İki"], await ImportTestHost.NamesAsync(browser, "product"));
    }

    private static List<string> NewGroups(Answer answer) =>
        [.. answer["newGroups"].EnumerateArray().Select(group => group.GetString()!)];

    private static async Task<string> CreateGroupAsync(HttpClient browser, string name, string? parent)
    {
        var created = await BffHarness.PostJsonAsync(browser, "/api/catalog/product-groups", new { name, parentId = parent });
        var body = await created.Content.ReadAsStringAsync(Ct);
        Assert.True(created.IsSuccessStatusCode, body);
        return BffHarness.Json(body).GetProperty("id").GetString()!;
    }

    /// <summary>Every group as <c>path:products</c>, parents before their subgroups.</summary>
    private static async Task<IReadOnlyList<string>> GroupsAsync(HttpClient browser)
    {
        var groups = BffHarness.Json(await browser.GetStringAsync("/api/catalog/product-groups", Ct)).EnumerateArray()
            .ToDictionary(group => group.GetProperty("id").GetString()!);
        return
        [
            .. groups.Values
                .Select(group => $"{Path(group)}:{group.GetProperty("productCount").GetInt32()}")
                .OrderBy(path => path[..path.LastIndexOf(':')], StringComparer.Ordinal),
        ];

        string Path(System.Text.Json.JsonElement group) =>
            group.GetProperty("parentId").GetString() is { } parent
                ? $"{Path(groups[parent])} / {group.GetProperty("name").GetString()}"
                : group.GetProperty("name").GetString()!;
    }
}
