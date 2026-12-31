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

    [Theory]
    [InlineData("columns=code")]
    [InlineData("word=unit:C62")]
    [InlineData("word=unit:NONE:ba%C4%9Flama")]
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
