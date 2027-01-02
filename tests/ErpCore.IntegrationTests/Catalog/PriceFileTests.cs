using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using ErpCore.Infrastructure.Import;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>
/// The price file (ERPCO-642): today's prices out, one draft in. No price changes until the draft is posted, a file that is wrong
/// anywhere saves nothing, and the cost column exists only for a member who may read costs.
/// </summary>
public sealed class PriceFileTests(PostgresFixture postgres, SharedHost host) : IAsyncLifetime, IClassFixture<PostgresFixture>, IClassFixture<SharedHost>
{
    private const string Download = "/api/catalog/price-setting/file";

    private const string Load = "/api/catalog/price-setting/import";

    private const string Documents = "/api/catalog/price-setting/documents";

    private SharedHost.Company _company = null!;

    private HttpClient Admin => _company.Browser;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _company = await host.OpenCompanyAsync("price-file");
    }

    public ValueTask DisposeAsync()
    {
        Admin.Dispose();
        return ValueTask.CompletedTask;
    }

    [Theory]
    [InlineData("xlsx", "")]
    [InlineData("csv", "")]
    [InlineData("csv", "&csv=excel-eu")]
    public async Task The_download_loads_back_in_another_company_with_the_same_codes_and_price_types(string format, string dialect)
    {
        string[] codes = ["00101", "-A1", "B"];
        var first = await SeedAsync(Admin, codes);
        await PriceAsync(_company, first.Lists["Sales"], first.Products["00101"], "8.1234");
        await PriceAsync(_company, first.Lists["Wholesale"], first.Products["00101"], "7.5");
        await PriceAsync(_company, first.Lists["Sales"], first.Products["-A1"], "99999.0001");
        // "B" has no price: its row is in the download and leaves nothing in the draft.
        var file = await DownloadAsync(Admin, $"format={format}{dialect}");

        var other = await host.OpenCompanyAsync("price-file-other");
        using var browser = other.Browser;
        var second = await SeedAsync(browser, codes);
        var loaded = await LoadAsync(browser, file, format);

        Assert.True(loaded.Status == HttpStatusCode.Created, loaded.Body);
        Assert.Equal((2, 3), (loaded.Json.GetProperty("products").GetInt32(), loaded.Json.GetProperty("prices").GetInt32()));
        Assert.Equal(
            ["-A1 Sales 99999.0001", "00101 Sales 8.1234", "00101 Wholesale 7.5"],
            await CellsAsync(browser, loaded.Json.GetProperty("id").GetGuid(), second));
        // The first company got nothing from the other's load.
        Assert.Equal(0, await DocumentsAsync(Admin));
    }

    [Fact]
    public async Task The_draft_holds_the_file_s_cells_and_changes_no_price_until_it_is_posted()
    {
        var seeded = await SeedAsync(Admin, "A", "B", "C");
        await PriceAsync(_company, seeded.Lists["Sales"], seeded.Products["A"], "10");
        await PriceAsync(_company, seeded.Lists["Wholesale"], seeded.Products["A"], "9");
        var before = await PricesAsync();

        var loaded = await LoadAsync(Admin, Csv("Kod,Ad,Sales,Wholesale\r\nA,ignored,\"11,25\",\r\nB,,,3\r\nC,,0,4\r\n"), "csv");

        Assert.True(loaded.Status == HttpStatusCode.Created, loaded.Body);
        var id = loaded.Json.GetProperty("id").GetGuid();
        Assert.Equal(["A Sales 11.25", "B Wholesale 3", "C Sales 0", "C Wholesale 4"], await CellsAsync(Admin, id, seeded));
        Assert.Equal(before, await PricesAsync());

        var posted = await BffHarness.PostJsonAsync(Admin, $"{Documents}/{id}/post", new { });
        Assert.True(posted.StatusCode == HttpStatusCode.OK, await posted.Content.ReadAsStringAsync(Ct));
        // The empty cell kept A's wholesale price, and the zero was not written.
        Assert.Equal(["A Sales 11.25", "A Wholesale 9", "B Wholesale 3", "C Wholesale 4"], await CurrentAsync(seeded));

        var unposted = await BffHarness.PostJsonAsync(Admin, $"{Documents}/{id}/unpost", new { });
        Assert.True(unposted.StatusCode == HttpStatusCode.OK, await unposted.Content.ReadAsStringAsync(Ct));
        Assert.Equal(before, await PricesAsync());
    }

    [Fact]
    public async Task One_bad_row_saves_no_document()
    {
        var seeded = await SeedAsync(Admin, "A", "B", "GONE");
        await SqlAsync($"UPDATE catalog.products SET deletion_marked = true WHERE id = '{seeded.Products["GONE"]}'");

        var refused = await LoadAsync(
            Admin, Csv("Kod,Sales\r\nA,1\r\nNOPE,2\r\nB,1.00001\r\nGONE,3\r\nA,4\r\n"), "csv");

        Assert.Equal((HttpStatusCode.UnprocessableEntity, "metadata.import_rows_invalid"), (refused.Status, refused.Code));
        Assert.Equal(
            [
                "2 metadata.import_duplicate_row",
                "3 catalog.price_file.product_unknown",
                "4 catalog.price_file.price_invalid",
                "5 catalog.price_file.product_marked",
                "6 metadata.import_duplicate_row",
            ],
            refused.Json.GetProperty("rows").EnumerateArray().SelectMany(row => row.GetProperty("errors").EnumerateArray()
                .Select(error => $"{row.GetProperty("row").GetInt32()} {error.GetProperty("code").GetString()}")));
        Assert.Equal(
            ["A", "NOPE", "1.00001", "GONE", "A"],
            refused.Json.GetProperty("rows").EnumerateArray().SelectMany(row => row.GetProperty("errors").EnumerateArray()
                .Select(error => error.GetProperty("typed").GetString())));
        Assert.Equal(0, await DocumentsAsync(Admin));
    }

    /// <summary>ERPCO-1120, decision 174: a bad row says the product's name and the column's header, not a column number.</summary>
    [Fact]
    public async Task A_bad_row_names_its_product_and_its_column()
    {
        await SeedAsync(Admin, "B");

        var refused = await LoadAsync(Admin, Csv("Kod,Ad,Sales\r\nB,Old name,1.00001\r\nNOPE,Shop name,2\r\nB,,3,stray\r\n"), "csv");

        Assert.Equal((HttpStatusCode.UnprocessableEntity, "metadata.import_rows_invalid"), (refused.Status, refused.Code));
        string? Text(JsonElement element, string name) => element.TryGetProperty(name, out var value) ? value.GetString() : null;
        Assert.Equal(
            [
                "B|Product B|Sales|catalog.price_file.price_invalid",
                "NOPE|Shop name||catalog.price_file.product_unknown",
                "B|Product B||metadata.import_cell_without_header",
            ],
            refused.Json.GetProperty("rows").EnumerateArray().SelectMany(row => row.GetProperty("errors").EnumerateArray()
                .Where(error => error.GetProperty("code").GetString() != "metadata.import_duplicate_row")
                .Select(error => $"{Text(row, "productCode")}|{Text(row, "productName")}|{Text(error, "header")}|{error.GetProperty("code").GetString()}")));
    }

    /// <summary>A spreadsheet opened the CSV and dropped the zeros of its codes (ERPCO-957): the refusal says which codes they may be.</summary>
    [Fact]
    public async Task A_code_without_its_zeros_is_refused_with_the_code_it_may_be()
    {
        var seeded = await SeedAsync(Admin, "00001", "0001", "00002", "3");
        await SqlAsync($"UPDATE catalog.products SET deletion_marked = true WHERE id = '{seeded.Products["0001"]}'");

        var refused = await LoadAsync(Admin, Csv("Malın kodu,Sales\r\n1,1\r\n2,2\r\n3,3\r\n4,4\r\n"), "csv");

        Assert.Equal((HttpStatusCode.UnprocessableEntity, "metadata.import_rows_invalid"), (refused.Status, refused.Code));
        Assert.Equal(
            ["2 1 00001", "3 2 00002", "5 4 -"],
            refused.Json.GetProperty("rows").EnumerateArray().Select(row =>
            {
                var error = Assert.Single(row.GetProperty("errors").EnumerateArray());
                Assert.Equal("catalog.price_file.product_unknown", error.GetProperty("code").GetString());
                var meant = error.TryGetProperty("meant", out var codes) ? string.Join(',', codes.EnumerateArray().Select(code => code.GetString())) : "-";
                return $"{row.GetProperty("row").GetInt32()} {error.GetProperty("typed").GetString()} {meant}";
            }));
        Assert.Equal(0, await DocumentsAsync(Admin));
    }

    /// <summary>101 and 00101 can be two products, and Excel writes both as the number 101. A text says which one it is.</summary>
    [Fact]
    public async Task A_number_that_fits_two_codes_is_refused_with_both_and_a_text_is_not()
    {
        var seeded = await SeedAsync(Admin, "101", "00101", "102", "00102", "103");
        await SqlAsync($"UPDATE catalog.products SET deletion_marked = true WHERE id = '{seeded.Products["00102"]}'");

        var refused = await LoadAsync(Admin, Book(101, 102, 103), "xlsx");

        Assert.Equal((HttpStatusCode.UnprocessableEntity, "metadata.import_rows_invalid"), (refused.Status, refused.Code));
        var row = Assert.Single(refused.Json.GetProperty("rows").EnumerateArray());
        var error = Assert.Single(row.GetProperty("errors").EnumerateArray());
        Assert.Equal((2, "metadata.import_code_two_ways", "101"), (row.GetProperty("row").GetInt32(), error.GetProperty("code").GetString(), error.GetProperty("typed").GetString()));
        Assert.Equal(["00101"], error.GetProperty("meant").EnumerateArray().Select(code => code.GetString()));
        Assert.Contains("the code 101 or 00101.", error.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Equal(0, await DocumentsAsync(Admin));

        var taken = await LoadAsync(Admin, Book("101", 102, 103), "xlsx");
        Assert.True((int)taken.Status < 300, taken.Code);
    }

    private static byte[] Book(params object[] codes)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("1");
        sheet.Cell(1, 1).Value = "Kod";
        sheet.Cell(1, 2).Value = "Sales";
        foreach (var (index, code) in codes.Index())
        {
            sheet.Cell(index + 2, 1).Value = XLCellValue.FromObject(code, CultureInfo.InvariantCulture);
            sheet.Cell(index + 2, 2).Value = 5;
        }

        using var file = new MemoryStream();
        workbook.SaveAs(file);
        return file.ToArray();
    }

    /// <summary>
    /// A large shop's file (ERPCO-1102): more prices than one document holds. The refusal says how large the file is and how to split
    /// it, by rows or by price columns, and a part of either size loads.
    /// </summary>
    [Fact]
    public async Task A_file_with_more_prices_than_a_document_holds_says_how_to_split_it()
    {
        var seeded = await SeedAsync(Admin, "L0");
        await CopyAsync("catalog.products", "'code', 'L' || n", $"t.id = '{seeded.Products["L0"]}'", 2000);
        var lists = await ListsAsync(10);
        string[] codes = [.. Enumerable.Range(0, 2001).Select(n => $"L{n}")];

        var refused = await LoadAsync(Admin, Prices(lists, codes), "csv");

        Assert.Equal((HttpStatusCode.UnprocessableEntity, "catalog.price_file.too_large"), (refused.Status, refused.Code));
        Assert.Equal((2001, 10, 20_010, 2000, 9), Size(refused.Json.GetProperty("size")));
        Assert.Equal(0, await DocumentsAsync(Admin));

        // A bad row and the size are said at once, not one after the other.
        var both = await LoadAsync(Admin, Prices(lists, [.. codes, "NOPE"]), "csv");
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "metadata.import_rows_invalid"), (both.Status, both.Code));
        Assert.Equal((2002, 10, 20_020, 2000, 9), Size(both.Json.GetProperty("size")));

        // A price cell that cannot be read counts too, so the size is not held back until it is corrected.
        var unread = await LoadAsync(Admin, [.. Prices(lists, codes[..2000]), .. Csv($"L2000{string.Concat(lists.Select(_ => ",1.200"))}\r\n")], "csv");
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "metadata.import_rows_invalid"), (unread.Status, unread.Code));
        Assert.Equal((2001, 10, 20_010, 2000, 9), Size(unread.Json.GetProperty("size")));

        // Either advice gets the file in.
        var byRows = await LoadAsync(Admin, Prices(lists, codes[..2000]), "csv");
        Assert.True(byRows.Status == HttpStatusCode.Created, byRows.Body);
        var byColumns = await LoadAsync(Admin, Prices(lists[..9], codes), "csv");
        Assert.True(byColumns.Status == HttpStatusCode.Created, byColumns.Body);
        Assert.Equal(2, await DocumentsAsync(Admin));
    }

    /// <summary>ERPCO-1118: the template of a large catalogue comes in parts, and each part loads back with every price filled.</summary>
    [Fact]
    public async Task Every_part_of_the_template_loads_back_as_it_is()
    {
        var seeded = await SeedAsync(Admin, "L0");
        await CopyAsync("catalog.products", "'code', 'L' || n", $"t.id = '{seeded.Products["L0"]}'", 2000);
        // Ten price types and the cost one: 2001 products with every price are 22011 prices, over one document.
        await ListsAsync(10);
        await SqlAsync(
            "INSERT INTO catalog.price_list_items (id, tenant_id, price_list_id, product_id, unit_price, valid_from) "
            + "SELECT gen_random_uuid(), l.tenant_id, l.id, p.id, 1, '2026-01-01' FROM catalog.price_lists l "
            + $"JOIN catalog.products p ON p.tenant_id = l.tenant_id WHERE l.tenant_id = '{_company.Tenant.Value}'");

        var whole = await LoadAsync(Admin, await DownloadAsync(Admin, "format=csv"), "csv");
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "catalog.price_file.too_large"), (whole.Status, whole.Code));

        var parts = await ReadAsync(Admin, $"{Download}/parts");
        Assert.Equal(
            (2001, 1818, 2),
            (parts.GetProperty("products").GetInt32(), parts.GetProperty("rowsPerFile").GetInt32(), parts.GetProperty("files").GetInt32()));

        var loaded = 0;
        foreach (var part in new[] { 1, 2 })
        {
            var load = await LoadAsync(Admin, await DownloadAsync(Admin, $"format=xlsx&part={part}"), "xlsx");
            Assert.True(load.Status == HttpStatusCode.Created, load.Body);
            loaded += load.Json.GetProperty("products").GetInt32();
        }

        Assert.Equal(2001, loaded);

        foreach (var missing in new[] { 0, 3 })
        {
            var refused = await Admin.GetAsync($"{Download}?format=csv&part={missing}", Ct);
            var body = await refused.Content.ReadAsStringAsync(Ct);
            Assert.True(refused.StatusCode == HttpStatusCode.BadRequest, body);
            Assert.Equal("catalog.price_file.part", BffHarness.Json(body).GetProperty("code").GetString());
            Assert.Equal(2, BffHarness.Json(body).GetProperty("files").GetInt32());
        }
    }

    /// <summary>Fewer rows do not help here: only columns can be taken out.</summary>
    [Fact]
    public async Task A_file_with_more_price_columns_than_a_document_holds_says_how_many_to_keep()
    {
        await SeedAsync(Admin, "A");
        var lists = await ListsAsync(21);

        var refused = await LoadAsync(Admin, Prices(lists, ["A"]), "csv");

        Assert.Equal((HttpStatusCode.UnprocessableEntity, "catalog.price_file.too_large"), (refused.Status, refused.Code));
        var size = refused.Json.GetProperty("size");
        Assert.Equal((1, 21, 20), (size.GetProperty("rows").GetInt32(), size.GetProperty("lists").GetInt32(), size.GetProperty("listsPerFile").GetInt32()));
        Assert.False(size.TryGetProperty("rowsPerFile", out _));
        Assert.Equal(0, await DocumentsAsync(Admin));
    }

    [Theory]
    [InlineData("Kod,Sales,Retail\r\nA,1,2\r\n", HttpStatusCode.BadRequest, "metadata.import_header_invalid")]
    [InlineData("Kod,Sales\r\nA,\r\n", HttpStatusCode.UnprocessableEntity, "catalog.price_file.no_prices")]
    [InlineData("Kod,Sales\r\n\"A,1\r\n", HttpStatusCode.BadRequest, "metadata.import_file_unreadable")]
    public async Task A_file_that_cannot_be_taken_whole_saves_no_document(string csv, HttpStatusCode status, string code)
    {
        await SeedAsync(Admin, "A");

        var refused = await LoadAsync(Admin, Csv(csv), "csv");

        Assert.Equal((status, code), (refused.Status, refused.Code));
        Assert.Equal(0, await DocumentsAsync(Admin));
    }

    [Fact]
    public async Task The_cost_column_exists_only_for_a_member_who_may_read_costs()
    {
        var seeded = await SeedAsync(Admin, "A");
        await PriceAsync(_company, seeded.Lists["Cost"], seeded.Products["A"], "55.5555");
        await PriceAsync(_company, seeded.Lists["Sales"], seeded.Products["A"], "70");
        string[] permissions = ["catalog.read", "catalog.write", "reporting.export"];
        using var without = await MemberWithAsync(permissions);
        using var with = await MemberWithAsync([.. permissions, "inventory.cost.read"]);

        var hidden = Encoding.UTF8.GetString(await DownloadAsync(without, "format=csv"));
        Assert.DoesNotContain("Cost", hidden, StringComparison.Ordinal);
        Assert.DoesNotContain("55.5555", hidden, StringComparison.Ordinal);
        Assert.Contains("70.0000", hidden, StringComparison.Ordinal);
        Assert.Contains("55.5555", Encoding.UTF8.GetString(await DownloadAsync(with, "format=csv")), StringComparison.Ordinal);

        var refused = await LoadAsync(without, Csv("Kod,Cost\r\nA,1\r\n"), "csv");
        Assert.Equal((HttpStatusCode.BadRequest, "metadata.import_header_invalid"), (refused.Status, refused.Code));
        Assert.Equal(0, await DocumentsAsync(Admin));

        // A cell under no column name could hold a cost.
        var stray = Csv("Kod,Sales\r\nA,1,98765\r\n");
        Assert.DoesNotContain("98765", (await LoadAsync(without, stray, "csv")).Body, StringComparison.Ordinal);
        Assert.Contains("\"typed\":\"98765\"", (await LoadAsync(with, stray, "csv")).Body, StringComparison.Ordinal);

        var loaded = await LoadAsync(with, Csv("Kod,Cost\r\nA,1\r\n"), "csv");
        Assert.True(loaded.Status == HttpStatusCode.Created, loaded.Body);
    }

    /// <summary>The price columns of another program are called otherwise; the person says which price type each is (ERPCO-960).</summary>
    [Fact]
    public async Task A_file_of_another_program_is_looked_at_and_loaded_with_what_was_said_about_it()
    {
        var seeded = await SeedAsync(Admin, "A");
        var file = Csv("Kod,Adı,Satış qiyməti,Qalıq\r\nA,Kabel,5,10\r\n");

        var look = await LoadAsync(Admin, file, "csv", "/columns?language=en");
        Assert.True(look.Status == HttpStatusCode.OK, look.Body);
        Assert.Equal(["Kod", "Ad", seeded.Lists["Sales"].ToString(), null], look.Json.GetProperty("columns").EnumerateArray().Select(column => column.GetProperty("field").GetString()));
        Assert.Equal(
            [.. (string[])["Code Kod", "Name Ad"], .. seeded.Lists.Select(list => $"{list.Key} {list.Value}").Order(StringComparer.Ordinal)],
            look.Json.GetProperty("fields").EnumerateArray()
                .Select(field => $"{field.GetProperty("label").GetString()} {field.GetProperty("name").GetString()}")
                .OrderBy(field => field is not ("Code Kod" or "Name Ad")).ThenBy(field => field, StringComparer.Ordinal));
        Assert.Equal("metadata.import_header_invalid", (await LoadAsync(Admin, file, "csv")).Code);
        Assert.Equal("metadata.import_choice_invalid", (await LoadAsync(Admin, file, "csv", "?columns=3")).Code);
        Assert.Equal(0, await DocumentsAsync(Admin));

        var loaded = await LoadAsync(Admin, file, "csv", $"?columns=3:{seeded.Lists["Sales"]},4:-");
        Assert.True(loaded.Status == HttpStatusCode.Created, loaded.Body);
        var document = Assert.Single((await ReadAsync(Admin, Documents)).EnumerateArray()).GetProperty("id").GetGuid();
        Assert.Equal(["A Sales 5"], await CellsAsync(Admin, document, seeded));
    }

    /// <summary>The next price list has the same columns, so it loads without a question while its price types are there (ERPCO-996).</summary>
    [Fact]
    public async Task What_was_said_about_a_price_list_is_remembered_and_a_hidden_cost_is_not_forgotten()
    {
        var seeded = await SeedAsync(Admin, "A");
        var file = Csv("Artikul,Satış qiyməti,Alış qiyməti\r\nA,5,3\r\n");
        using var without = await MemberWithAsync(["catalog.read", "catalog.write"]);

        Assert.Equal("metadata.import_header_invalid", (await LoadAsync(Admin, file, "csv")).Code);
        var first = await LoadAsync(Admin, file, "csv", $"?columns=1:Kod,2:{seeded.Lists["Sales"]},3:{seeded.Lists["Cost"]}");
        Assert.True(first.Status == HttpStatusCode.Created, first.Body);
        Assert.False(first.Json.GetProperty("remembered").GetBoolean());

        // Who may not see costs is asked about that column, learns nothing of it, and does not change what the others get.
        var asked = await LoadAsync(without, file, "csv");
        Assert.Equal("metadata.import_header_invalid", asked.Code);
        Assert.DoesNotContain(seeded.Lists["Cost"].ToString(), (await LoadAsync(without, file, "csv", "/columns")).Body, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Created, (await LoadAsync(without, file, "csv", "?columns=3:-")).Status);

        var second = await LoadAsync(Admin, file, "csv");
        Assert.True(second.Status == HttpStatusCode.Created, second.Body);
        Assert.True(second.Json.GetProperty("remembered").GetBoolean());
        Assert.Equal(["A Cost 3", "A Sales 5"], (await CellsAsync(Admin, second.Json.GetProperty("id").GetGuid(), seeded)).Order(StringComparer.Ordinal));
    }

    /// <summary>The company may call its cost price type anything; its column is still not for others to say (ERPCO-1053).</summary>
    [Fact]
    public async Task A_renamed_cost_price_type_is_not_remembered_as_another_column()
    {
        var seeded = await SeedAsync(Admin, "A");
        await SqlAsync($"UPDATE catalog.price_lists SET name = 'Supply' WHERE id = '{seeded.Lists["Cost"]}'");
        var file = Csv("Kod,Sales,Supply\r\nA,5,3\r\n");
        using var without = await MemberWithAsync(["catalog.read", "catalog.write"]);

        var theirs = await LoadAsync(without, file, "csv", "?columns=3:Ad");
        Assert.True(theirs.Status == HttpStatusCode.Created, theirs.Body);

        var next = await LoadAsync(Admin, file, "csv");
        Assert.True(next.Status == HttpStatusCode.Created, next.Body);
        Assert.False(next.Json.GetProperty("remembered").GetBoolean());
        Assert.Equal(["A Cost 3", "A Sales 5"], (await CellsAsync(Admin, next.Json.GetProperty("id").GetGuid(), seeded)).Order(StringComparer.Ordinal));
    }

    /// <summary>The price list of another program (ERPCO-995): a title above the column names and a total under the prices.</summary>
    [Fact]
    public async Task A_title_and_a_total_row_make_no_price()
    {
        var seeded = await SeedAsync(Admin, "A");
        var file = Csv("Qiymət siyahısı,,\r\n,,\r\nKod,Adı,Sales\r\nA,Kabel,5\r\n,Cəmi,5\r\n");

        var look = await LoadAsync(Admin, file, "csv", "/columns");
        Assert.True(look.Status == HttpStatusCode.OK, look.Body);
        Assert.Equal((3, 1), (look.Json.GetProperty("headerRow").GetInt32(), look.Json.GetProperty("rows").GetInt32()));
        Assert.Equal("metadata.import_rows_invalid", (await LoadAsync(Admin, file, "csv", "?keepTotals=true")).Code);
        Assert.Equal("metadata.import_choice_invalid", (await LoadAsync(Admin, file, "csv", "?headerRow=2")).Code);
        Assert.Equal(0, await DocumentsAsync(Admin));

        var loaded = await LoadAsync(Admin, file, "csv");
        Assert.True(loaded.Status == HttpStatusCode.Created, loaded.Body);
        Assert.Equal(3, loaded.Json.GetProperty("headerRow").GetInt32());
        Assert.Equal(5, Assert.Single(loaded.Json.GetProperty("totals").EnumerateArray()).GetProperty("row").GetInt32());
        var document = Assert.Single((await ReadAsync(Admin, Documents)).EnumerateArray()).GetProperty("id").GetGuid();
        Assert.Equal(["A Sales 5"], await CellsAsync(Admin, document, seeded));
    }

    [Fact]
    public async Task A_look_names_no_cost_to_a_member_who_may_not_read_costs()
    {
        var seeded = await SeedAsync(Admin, "A");
        var file = Csv("Kod,Cost,Sales\r\nA,98765,7\r\n");
        using var without = await MemberWithAsync(["catalog.read", "catalog.write"]);

        var hidden = (await LoadAsync(without, file, "csv", "/columns")).Body;
        Assert.DoesNotContain("98765", hidden, StringComparison.Ordinal);
        Assert.DoesNotContain(seeded.Lists["Cost"].ToString(), hidden, StringComparison.Ordinal);
        Assert.Contains("\"7\"", hidden, StringComparison.Ordinal);
        Assert.Contains("98765", (await LoadAsync(Admin, file, "csv", "/columns")).Body, StringComparison.Ordinal);

        // Nor when the row of figures is picked for the column names.
        Assert.DoesNotContain("98765", (await LoadAsync(without, file, "csv", "/columns?headerRow=2")).Body, StringComparison.Ordinal);

        var refused = await LoadAsync(without, file, "csv", $"?columns=2:{seeded.Lists["Cost"]}");
        Assert.Equal((HttpStatusCode.BadRequest, "metadata.import_header_invalid"), (refused.Status, refused.Code));
    }

    [Fact]
    public async Task A_download_leaves_one_audit_row()
    {
        await DownloadAsync(Admin, "format=csv");

        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.Equal(1L, await TestDatabase.CountAsync(
            owner,
            $"SELECT count(*) FROM audit.entries WHERE tenant_id = '{_company.Tenant.Value}' AND entity_type = 'catalog.prices' AND action = 'export'",
            Ct));
    }

    /// <summary>The products and price types of a company, by code and by name.</summary>
    private sealed record Seeded(Dictionary<string, Guid> Products, Dictionary<string, Guid> Lists);

    private static async Task<Seeded> SeedAsync(HttpClient browser, params string[] codes)
    {
        var products = new Dictionary<string, Guid>();
        foreach (var code in codes)
        {
            var data = new Dictionary<string, object?>
            {
                ["code"] = code,
                ["name"] = $"Product {code}",
                ["kind"] = "goods",
                ["unit"] = "C62",
                ["vatRate"] = "23",
                ["isActive"] = true,
            };
            var response = await BffHarness.PostJsonAsync(browser, "/api/metadata/records/product", new { data });
            Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
            products[code] = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        }

        var lists = (await ReadAsync(browser, "/api/catalog/price-lists")).EnumerateArray()
            .ToDictionary(list => list.GetProperty("name").GetString()!, list => list.GetProperty("id").GetGuid());
        return new Seeded(products, lists);
    }

    /// <summary>The draft's prices as "code list price", sorted.</summary>
    private static async Task<List<string>> CellsAsync(HttpClient browser, Guid document, Seeded seeded)
    {
        var view = await ReadAsync(browser, $"{Documents}/{document}");
        var lists = seeded.Lists.ToDictionary(pair => pair.Value, pair => pair.Key);
        return [.. view.GetProperty("lines").EnumerateArray()
            .SelectMany(line => line.GetProperty("cells").EnumerateArray().Select(cell =>
                $"{line.GetProperty("code").GetString()} {lists[cell.GetProperty("priceListId").GetGuid()]} {cell.GetProperty("newUnitPrice").GetString()}"))
            .Order(StringComparer.Ordinal)];
    }

    /// <summary>The prices in force now, as "code list price", sorted.</summary>
    private async Task<List<string>> CurrentAsync(Seeded seeded)
    {
        var products = string.Concat(seeded.Products.Values.Select(id => $"&productId={id}"));
        var lists = string.Concat(seeded.Lists.Values.Select(id => $"&priceListId={id}"));
        var view = await ReadAsync(Admin, $"/api/catalog/price-setting/current-prices?on=2099-01-01{products}{lists}");
        var names = seeded.Lists.ToDictionary(pair => pair.Value, pair => pair.Key);
        return [.. view.GetProperty("products").EnumerateArray()
            .SelectMany(product => product.GetProperty("prices").EnumerateArray().Select(price =>
                $"{product.GetProperty("code").GetString()} {names[price.GetProperty("priceListId").GetGuid()]} {price.GetProperty("unitPrice").GetString()}"))
            .Order(StringComparer.Ordinal)];
    }

    /// <summary>Every stored price row of the company.</summary>
    private async Task<List<string>> PricesAsync()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.StringsAsync(
            owner,
            $"SELECT concat_ws(' ', price_list_id, product_id, unit_price, valid_from) FROM catalog.price_list_items WHERE tenant_id = '{_company.Tenant.Value}' ORDER BY 1",
            Ct);
    }

    private static async Task<int> DocumentsAsync(HttpClient browser) => (await ReadAsync(browser, Documents)).GetArrayLength();

    /// <summary>Names of that many price types, made where the company has fewer.</summary>
    private async Task<string[]> ListsAsync(int count)
    {
        var names = (await ReadAsync(Admin, "/api/catalog/price-lists")).EnumerateArray()
            .Select(list => list.GetProperty("name").GetString()!)
            .Where(name => name is "Sales" or "Wholesale")
            .ToList();
        for (var n = names.Count; n < count; n++)
        {
            await CopyAsync(
                "catalog.price_lists",
                $"'name', 'Extra {n}', 'is_default', false, 'standard_kind', null",
                $"t.tenant_id = '{_company.Tenant.Value}' AND t.name = 'Sales'",
                1);
            names.Add($"Extra {n}");
        }

        return [.. names];
    }

    /// <summary>Copies one row of a table as often as asked, with new ids and these values; computed columns are left to the server.</summary>
    private async Task CopyAsync(string table, string values, string where, int times)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var parts = table.Split('.');
        var columns = Assert.Single(await TestDatabase.StringsAsync(
            owner,
            $"SELECT string_agg(quote_ident(column_name), ', ') FROM information_schema.columns WHERE table_schema = '{parts[0]}' AND table_name = '{parts[1]}' AND is_generated = 'NEVER'",
            Ct));
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO {table} ({columns}) SELECT {columns} FROM (SELECT (jsonb_populate_record(t, jsonb_build_object('id', gen_random_uuid(), {values}))).* "
            + $"FROM {table} t, generate_series(1, {times}) n WHERE {where}) copies",
            Ct);
    }

    /// <summary>A file with a price in every cell.</summary>
    private static byte[] Prices(string[] lists, string[] codes) =>
        Csv($"Kod,{string.Join(",", lists)}\r\n{string.Concat(codes.Select(code => $"{code}{string.Concat(lists.Select(_ => ",1"))}\r\n"))}");

    private static (int Rows, int Lists, int Prices, int RowsPerFile, int ListsPerFile) Size(JsonElement size) => (
        size.GetProperty("rows").GetInt32(),
        size.GetProperty("lists").GetInt32(),
        size.GetProperty("prices").GetInt32(),
        size.GetProperty("rowsPerFile").GetInt32(),
        size.GetProperty("listsPerFile").GetInt32());

    private static byte[] Csv(string text) => Encoding.UTF8.GetBytes(text);

    private static async Task<byte[]> DownloadAsync(HttpClient browser, string query)
    {
        var response = await browser.GetAsync($"{Download}?{query}", Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var bytes = await response.Content.ReadAsByteArrayAsync(Ct);
        if (query.StartsWith("format=xlsx", StringComparison.Ordinal))
        {
            // A code with leading zeros stays a text cell, so a spreadsheet keeps it.
            using var workbook = new XLWorkbook(new MemoryStream(bytes));
            Assert.All(workbook.Worksheet(1).Column(1).CellsUsed(), cell => Assert.Equal(XLDataType.Text, cell.DataType));
        }

        return bytes;
    }

    private static async Task<Answered> LoadAsync(HttpClient browser, byte[] file, string format, string more = "")
    {
        var content = new ByteArrayContent(file);
        content.Headers.ContentType = new MediaTypeHeaderValue(format == "xlsx" ? ImportFormats.XlsxContentType : ImportFormats.CsvContentType);
        var request = new HttpRequestMessage(HttpMethod.Post, Load + more) { Content = content };
        request.Headers.Add("X-XSRF-TOKEN", await BffHarness.XsrfTokenAsync(browser));
        var response = await browser.SendAsync(request, Ct);
        return new Answered(response.StatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    private sealed record Answered(HttpStatusCode Status, string Body)
    {
        public JsonElement Json => BffHarness.Json(Body);

        public string? Code => Json.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static async Task<JsonElement> ReadAsync(HttpClient browser, string path)
    {
        var response = await browser.GetAsync(path, Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path}: {(int)response.StatusCode} {body}");
        return BffHarness.Json(body);
    }

    /// <summary>A member of the company whose one role holds just these permissions.</summary>
    private async Task<HttpClient> MemberWithAsync(string[] permissions)
    {
        var role = $"r-{Guid.NewGuid():N}";
        await SqlAsync($"INSERT INTO identity.tenant_roles (id, tenant_id, name) VALUES (gen_random_uuid(), '{_company.Tenant.Value}', '{role}')");
        foreach (var permission in permissions)
        {
            await SqlAsync($"INSERT INTO identity.tenant_role_permissions (role_id, permission, tenant_id) SELECT id, '{permission}', tenant_id FROM identity.tenant_roles WHERE name = '{role}'");
        }

        var email = $"price-file-{Guid.NewGuid():N}@example.com";
        Assert.Equal(HttpStatusCode.Created, (await BffHarness.InviteAsync(Admin, email, [role])).StatusCode);
        await host.Harness.AcceptInvitationAsync(email);
        var browser = host.Harness.NewBrowser();
        await BffHarness.LoginAsync(browser, email);
        return browser;
    }

    private Task PriceAsync(SharedHost.Company company, Guid list, Guid product, string price) =>
        SqlAsync($"INSERT INTO catalog.price_list_items (id, tenant_id, price_list_id, product_id, unit_price, valid_from) VALUES (gen_random_uuid(), '{company.Tenant.Value}', '{list}', '{product}', {price}, '2026-01-01')");

    private async Task SqlAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(owner, sql, Ct);
    }
}
