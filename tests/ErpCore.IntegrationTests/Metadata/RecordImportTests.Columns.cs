using System.Net;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;

namespace ErpCore.IntegrationTests.Metadata;

/// <summary>A file of another program as it is (ERPCO-960): what its columns are is asked first, and said with the check and the load.</summary>
public sealed partial class RecordImportTests
{
    private const string OldProgram =
        "Kod,Adı,Ölçü vahidi,Barkod,Qrup,Satış qiyməti,Alış qiyməti,Qalıq\n"
        + "A-1,Kabel,ədəd,4760001,Elektrik,5,3,10\nA-2,Lampa,bağlama,4760002,Elektrik,7,4,2\nA-3,Boya,bağlama,,,9,6,0\n";

    private const string Matched = "columns=4:-,6:-,7:-,8:-&word=unit:SET:ba%C4%9Flama";

    [Fact]
    public async Task A_look_says_what_each_column_and_word_is_and_writes_nothing()
    {
        var browser = await host.CompanyAsync();

        var look = await ImportTestHost.LookAsync(browser, "product", OldProgram, "language=az");

        Assert.Equal(200, look.Status);
        Assert.Equal(3, look["rows"].GetInt32());
        Assert.Equal(
            ["1 Kod code", "2 Adı name", "3 Ölçü vahidi unit", "4 Barkod unknown", "5 Qrup group", "6 Satış qiyməti unknown prices",
                "7 Alış qiyməti unknown prices,openingStock", "8 Qalıq unknown openingStock"],
            look["columns"].EnumerateArray().Select(Described));
        Assert.Equal(["4760001", "4760002"], Strings(look["columns"][3].GetProperty("samples")));
        Assert.Equal(["bağlama  2", "ədəd C62 1"], look["words"].EnumerateArray().Select(word =>
            $"{word.GetProperty("word").GetString()} {word.GetProperty("value").GetString()} {word.GetProperty("rows").GetInt32()}"));
        Assert.Equal(2, look["wordCount"].GetInt32());
        var fields = look["fields"].EnumerateArray().ToDictionary(field => field.GetProperty("name").GetString()!);
        Assert.Equal(("Kod", true), (fields["code"].GetProperty("label").GetString(), fields["code"].GetProperty("needed").GetBoolean()));
        Assert.False(fields["unit"].GetProperty("needed").GetBoolean());
        Assert.Contains(fields["unit"].GetProperty("options").EnumerateArray(), option => option.GetProperty("value").GetString() == "SET");
        Assert.DoesNotContain("isActive", fields.Keys);
        Assert.Empty(await ImportTestHost.NamesAsync(browser, "product"));

        var said = await ImportTestHost.LookAsync(browser, "product", OldProgram, Matched);
        Assert.All(said["columns"].EnumerateArray(), column => Assert.Equal(JsonValueKind.Null, column.GetProperty("problem").ValueKind));
        Assert.All(said["words"].EnumerateArray(), word => Assert.Equal(JsonValueKind.String, word.GetProperty("value").ValueKind));
    }

    [Fact]
    public async Task A_file_of_another_program_is_loaded_with_what_was_said_about_it()
    {
        var browser = await host.CompanyAsync();

        Assert.Equal("metadata.import_header_invalid", (await ImportTestHost.ImportAsync(browser, "product", OldProgram, apply: false)).Code);
        var check = await ImportTestHost.ImportAsync(browser, "product", OldProgram, apply: false, Matched);
        Assert.Equal((200, 3), (check.Status, check["counts"].GetProperty("new").GetInt32()));
        var applied = await ImportTestHost.ImportAsync(browser, "product", OldProgram, apply: true, Matched);

        Assert.Equal(["created", "created", "created"], applied.Outcomes);
        Assert.Equal(
            ["A-1 C62", "A-2 SET", "A-3 SET"],
            (await ImportTestHost.RecordsAsync(browser, "product"))
                .Select(record => record.GetProperty("data"))
                .Select(data => $"{data.GetProperty("code").GetString()} {data.GetProperty("unit").GetString()}")
                .Order(StringComparer.Ordinal));
    }

    /// <summary>The corrected file has the same columns, so nobody matches them again; another company and another kind of file do (ERPCO-996).</summary>
    [Fact]
    public async Task What_was_said_about_a_file_is_remembered_for_the_company_and_the_kind_of_file()
    {
        const string Bad = "Artikul,Adı,Ölçü vahidi,Rəng\nA-1,Kabel,bağlama,ağ\n,Lampa,bağlama,ağ\n";
        const string Corrected = "ARTİKUL,Adı,Ölçü vahidi,Rəng\nA-1,Kabel,bağlama,ağ\nA-2,Lampa,Bağlama,ağ\n";
        const string Choice = "columns=1:code,4:-&word=unit:SET:ba%C4%9Flama";
        var browser = await host.CompanyAsync();

        var first = await ImportTestHost.LookAsync(browser, "product", Bad);
        Assert.Equal(("1 Artikul code suggested", false), (Described(first["columns"][0]), first["remembered"].GetBoolean()));
        // A look only asks, so it leaves nothing behind.
        await ImportTestHost.LookAsync(browser, "product", Bad, Choice);
        Assert.Equal("metadata.import_header_invalid", (await ImportTestHost.ImportAsync(browser, "product", Bad, apply: false)).Code);

        var check = await ImportTestHost.ImportAsync(browser, "product", Bad, apply: false, Choice);
        Assert.Equal((200, 1, false), (check.Status, check["counts"].GetProperty("invalid").GetInt32(), check["remembered"].GetBoolean()));

        var corrected = await ImportTestHost.ImportAsync(browser, "product", Corrected, apply: false);
        Assert.Equal((200, 2, true), (corrected.Status, corrected["counts"].GetProperty("new").GetInt32(), corrected["remembered"].GetBoolean()));
        var look = await ImportTestHost.LookAsync(browser, "product", Corrected);
        Assert.Equal((true, "1 ARTİKUL code"), (look["remembered"].GetBoolean(), Described(look["columns"][0])));

        var other = await host.CompanyAsync();
        Assert.Equal("metadata.import_header_invalid", (await ImportTestHost.ImportAsync(other, "product", Corrected, apply: false)).Code);
        Assert.Equal("4 Rəng unknown", Described((await ImportTestHost.LookAsync(browser, "customer", Corrected))["columns"][3]));

        // What is said now wins, and is what the next file is read by.
        var changed = await ImportTestHost.ImportAsync(browser, "product", Corrected, apply: false, "columns=4:article");
        Assert.Equal(200, changed.Status);
        Assert.Equal("4 Rəng article", Described((await ImportTestHost.LookAsync(browser, "product", Corrected))["columns"][3]));

        var loaded = await ImportTestHost.ImportAsync(browser, "product", Corrected, apply: true, "columns=4:-");
        Assert.Equal(["created", "created"], loaded.Outcomes);
        Assert.True(loaded["remembered"].GetBoolean());
        Assert.All(await ImportTestHost.RecordsAsync(browser, "product"), record =>
            Assert.Equal("SET", record.GetProperty("data").GetProperty("unit").GetString()));
    }

    /// <summary>A row of goods picked as the header row heads the columns with names; the company's memory keeps no text (ERPCO-1056).</summary>
    [Fact]
    public async Task A_row_of_data_picked_as_the_header_row_leaves_no_text_behind()
    {
        const string File = "Kod,Adı,Ölçü vahidi\nAysel,Quliyeva Aysel,ədəd\nA-2,Lampa,ədəd\n";
        var browser = await host.CompanyAsync();

        var check = await ImportTestHost.ImportAsync(browser, "product", File, apply: false, "headerRow=2&columns=1:code,2:name,3:unit");
        Assert.Equal(200, check.Status);

        // Every company's rows: none of this class may hold a text.
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, TestContext.Current.CancellationToken);
        var kept = await TestDatabase.StringsAsync(owner, "SELECT text FROM metadata.import_choices", TestContext.Current.CancellationToken);
        Assert.True(kept.Count >= 3, $"{kept.Count} choices kept");
        Assert.All(kept, text => Assert.Matches("^[0-9a-f]{64}$", text));
    }

    /// <summary>The goods report of another program (ERPCO-995): a title, an empty row, the column names, the goods and their total.</summary>
    [Fact]
    public async Task A_title_and_a_total_row_are_left_out_named_and_can_be_changed()
    {
        const string Report = "Malların siyahısı,,\n,,\nKod,Adı,Ölçü vahidi\nA-1,Kabel,ədəd\nA-2,Lampa,ədəd\n,Cəmi,2\n";
        var browser = await host.CompanyAsync();

        var look = await ImportTestHost.LookAsync(browser, "product", Report, "language=az");
        Assert.Equal((200, 3, 2), (look.Status, look["headerRow"].GetInt32(), look["rows"].GetInt32()));
        Assert.Equal(["6 Cəmi"], look["totals"].EnumerateArray().Select(Total));
        Assert.Equal([1, 2, 3, 4, 5, 6], look["firstRows"].EnumerateArray().Select(row => row.GetProperty("row").GetInt32()));
        Assert.Equal("Malların siyahısı", look["firstRows"][0].GetProperty("cells")[0].GetString());

        var check = await ImportTestHost.ImportAsync(browser, "product", Report, apply: false);
        Assert.Equal((200, 2), (check.Status, check["counts"].GetProperty("new").GetInt32()));
        Assert.Equal([4, 5], check["rows"].EnumerateArray().Select(row => row.GetProperty("number").GetInt32()));
        Assert.Equal((3, "6 Cəmi"), (check["headerRow"].GetInt32(), Total(Assert.Single(check["totals"].EnumerateArray()))));

        // A row that is kept is a row like any other: it has no code, and one bad row loads nothing.
        var kept = await ImportTestHost.ImportAsync(browser, "product", Report, apply: true, "keepTotals=true");
        Assert.Equal((422, "metadata.import_rows_invalid"), (kept.Status, kept.Code));
        Assert.Equal("metadata.import_choice_invalid", (await ImportTestHost.ImportAsync(browser, "product", Report, apply: false, "headerRow=2")).Code);
        var other = await ImportTestHost.ImportAsync(browser, "product", Report, apply: false, "headerRow=4");
        Assert.Equal("metadata.import_header_invalid", other.Code);
        Assert.Empty(await ImportTestHost.NamesAsync(browser, "product"));

        var loaded = await ImportTestHost.ImportAsync(browser, "product", Report, apply: true, "headerRow=3");
        Assert.Equal(["created", "created"], loaded.Outcomes);
        Assert.Equal((3, 1), (loaded["headerRow"].GetInt32(), loaded["totals"].GetArrayLength()));
    }

    private static string Total(JsonElement total) => $"{total.GetProperty("row").GetInt32()} {total.GetProperty("word").GetString()}";

    [Theory]
    [InlineData("columns=code")]
    [InlineData("word=unit:C62")]
    [InlineData("word=unit:NONE:ba%C4%9Flama")]
    [InlineData("headerRow=11")]
    [InlineData("keepTotals=yes")]
    public async Task What_cannot_be_read_as_a_choice_is_refused(string query)
    {
        var browser = await host.CompanyAsync();
        var refused = await ImportTestHost.ImportAsync(browser, "product", TwoProducts, apply: false, query);
        var look = await ImportTestHost.LookAsync(browser, "product", TwoProducts, query);

        Assert.Equal(((int)HttpStatusCode.BadRequest, "metadata.import_choice_invalid"), (refused.Status, refused.Code));
        Assert.Equal((refused.Status, refused.Code), (look.Status, look.Code));
    }

    [Fact]
    public async Task A_balance_in_a_file_of_customers_is_named_as_a_debt_too()
    {
        var look = await ImportTestHost.LookAsync(await host.CompanyAsync(), "customer", "Ad,Qalıq\nAlfa MMC,5\n");

        Assert.Equal("2 Qalıq unknown openingStock,debts", Described(look["columns"][1]));
    }

    private static string Described(JsonElement column) => string.Join(' ', new[]
    {
        column.GetProperty("column").GetInt32().ToString(System.Globalization.CultureInfo.InvariantCulture),
        column.GetProperty("header").GetString(),
        column.GetProperty("field").GetString(),
        column.GetProperty("problem").GetString(),
        string.Join(',', Strings(column.GetProperty("elsewhere"))),
    }.Where(part => !string.IsNullOrEmpty(part)));

    private static IEnumerable<string?> Strings(JsonElement list) => list.EnumerateArray().Select(item => item.GetString());
}
