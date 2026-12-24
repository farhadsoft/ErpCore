using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Import;
using ErpCore.Modules.Metadata.Application;
using ErpCore.Modules.Metadata.Application.Import;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Metadata.Tests.Import;

/// <summary>Which field a column is, and what a cell becomes: nothing is guessed, and what cannot be told is named.</summary>
public sealed class ImportFieldsTests
{
    private static readonly Currency Manat = new("AZN");

    [Theory]
    [InlineData("code", "name")]
    [InlineData("CODE", "Name")]
    [InlineData("Kod", "Ad")]
    [InlineData("kod", "AD")]
    [InlineData("Код", "Назва")]
    public void A_header_is_a_field_name_or_its_label_in_any_language(string code, string name) =>
        Assert.Equal(["code", "name"], Bound(Product(), code, name));

    /// <summary>A capital of the Azerbaijani ı is I and of i is İ; a header typed in capitals still names its field.</summary>
    [Theory]
    [InlineData("VAHİD")]
    [InlineData("VAHID")]
    [InlineData("vahıd")]
    public void The_letters_i_are_one_letter(string header) =>
        Assert.Equal(["code", "name", "unit"], Bound(Product(), "code", "name", header));

    [Fact]
    public void Every_wrong_header_is_named_at_once()
    {
        var error = Product().Bind(Header("Qiymət", "name", "Ad", "Aktiv", "group")).Error!;

        Assert.Equal("metadata.import_header_invalid", error.Code);
        Assert.Equal(
            [
                new ImportHeaderProblem(1, "Qiymət", null, "unknown"),
                new ImportHeaderProblem(3, "Ad", "name", "repeated"),
                new ImportHeaderProblem(4, "Aktiv", "isActive", "unsupported"),
                new ImportHeaderProblem(5, "group", "group", "unsupported"),
                new ImportHeaderProblem(null, null, "code", "missing"),
            ],
            Assert.IsType<List<ImportHeaderProblem>>(error.Extensions!["columns"]));
    }

    [Fact]
    public void A_label_two_fields_share_is_ambiguous_and_the_field_name_still_works()
    {
        var fields = Product(new JsonObject
        {
            ["name"] = "x_kod",
            ["type"] = "string",
            ["label"] = new JsonObject { ["en"] = "Own code", ["az"] = "Kod" },
        });

        Assert.Equal("ambiguous", Assert.IsType<List<ImportHeaderProblem>>(fields.Bind(Header("Kod", "name")).Error!.Extensions!["columns"])[0].Problem);
        Assert.Equal(["code", "name", "x_kod"], Bound(fields, "code", "name", "x_kod"));

        // So the template heads both columns with something that comes back.
        Assert.Equal("code", fields.HeaderOf(Field(fields, "code"), "az"));
        Assert.Equal("x_kod", fields.HeaderOf(Field(fields, "x_kod"), "az"));
        Assert.Equal("Ad", fields.HeaderOf(Field(fields, "name"), "az"));
    }

    [Fact]
    public void A_label_that_reads_as_a_formula_does_not_head_a_column()
    {
        var fields = Product(new JsonObject
        {
            ["name"] = "x_margin",
            ["type"] = "number",
            ["label"] = new JsonObject { ["en"] = "=Margin" },
        });

        Assert.Equal("x_margin", fields.HeaderOf(Field(fields, "x_margin"), "en"));
    }

    [Fact]
    public void An_archived_field_is_not_there_and_a_required_own_field_must_be()
    {
        JsonObject Own(bool archived) => new()
        {
            ["name"] = "x_shelf",
            ["type"] = "string",
            ["required"] = true,
            ["archived"] = archived,
            ["label"] = new JsonObject { ["en"] = "Shelf" },
        };

        Assert.Equal(["code", "name"], Bound(Product(Own(archived: true)), "code", "name"));
        var problem = Assert.Single(Assert.IsType<List<ImportHeaderProblem>>(
            Product(Own(archived: false)).Bind(Header("code", "name")).Error!.Extensions!["columns"]));
        Assert.Equal(new ImportHeaderProblem(null, null, "x_shelf", "missing"), problem);
    }

    [Theory]
    [InlineData("12,5", "12.5")]
    [InlineData("12.5", "12.5")]
    [InlineData("1,234.5", "1,234.5")]
    [InlineData("1,234,5", "1,234,5")]
    public void One_comma_is_a_decimal_comma(string typed, string expected)
    {
        Assert.Equal(expected, (string?)Read("number", typed).Value);
        var money = Read("money", typed).Value!;
        Assert.Equal(expected, (string?)money["amount"]);
        Assert.Equal("AZN", (string?)money["currency"]);
    }

    [Theory]
    [InlineData("Bəli", true)]
    [InlineData("YES", true)]
    [InlineData("1", true)]
    [InlineData("xeyr", false)]
    [InlineData("0", false)]
    public void Yes_and_no_are_read(string typed, bool expected) => Assert.Equal(expected, (bool?)Read("boolean", typed).Value);

    [Fact]
    public void Any_other_word_for_yes_is_passed_on_to_be_refused() => Assert.Equal("hə", (string?)Read("boolean", "hə").Value);

    [Theory]
    [InlineData("Ədəd", "C62")]
    [InlineData("kiloqram", "KGM")]
    [InlineData("mtr", "MTR")]
    [InlineData("vedrə", "vedrə")]
    public void A_choice_is_its_value_or_its_label(string typed, string expected) =>
        Assert.Equal(expected, (string?)ImportCells.Read(Field(Product(), "unit"), new ImportCell(ImportCellKind.Text, typed), Manat).Value);

    [Fact]
    public void A_label_two_choices_share_is_refused()
    {
        var fields = Product(new JsonObject
        {
            ["name"] = "x_size",
            ["type"] = "enum",
            ["label"] = new JsonObject { ["en"] = "Size" },
            ["options"] = new JsonArray(
                new JsonObject { ["value"] = "s1", ["label"] = new JsonObject { ["en"] = "Small" } },
                new JsonObject { ["value"] = "s2", ["label"] = new JsonObject { ["en"] = "small" } }),
        });

        var (value, problem) = ImportCells.Read(Field(fields, "x_size"), new ImportCell(ImportCellKind.Text, "SMALL"), Manat);

        Assert.Null(value);
        Assert.Equal("metadata.import_option_ambiguous", problem!.Code);
    }

    [Theory]
    [InlineData("code", ImportCellKind.Number, "metadata.import_cell_not_text")]
    [InlineData("name", ImportCellKind.Number, null)]
    [InlineData("name", ImportCellKind.Date, "metadata.import_cell_not_text")]
    [InlineData("name", ImportCellKind.Formula, "metadata.import_cell_formula")]
    [InlineData("name", ImportCellKind.Error, "metadata.import_cell_error")]
    public void A_cell_that_lost_what_was_typed_is_refused(string field, ImportCellKind kind, string? code) =>
        Assert.Equal(code, ImportCells.Read(Field(Product(), field), new ImportCell(kind, "7"), Manat).Problem?.Code);

    [Theory]
    [InlineData("a\nb")]
    [InlineData("a\u0000b")]
    [InlineData("a\tb")]
    public void A_character_that_cannot_be_stored_is_refused(string text) =>
        Assert.Equal(
            "metadata.import_cell_characters",
            ImportCells.Read(Field(Product(), "name"), new ImportCell(ImportCellKind.Text, text), Manat).Problem!.Code);

    /// <summary>Half a surrogate pair is no character. An attribute cannot carry one, so it is written here.</summary>
    [Fact]
    public void Half_a_character_is_refused() => A_character_that_cannot_be_stored_is_refused("a\uD83Db");

    [Fact]
    public void An_emoji_is_a_character_like_any_other() =>
        Assert.Null(ImportCells.Read(Field(Product(), "name"), new ImportCell(ImportCellKind.Text, "a\uD83D\uDE00"), Manat).Problem);

    [Theory]
    [InlineData("supplier")]
    [InlineData("invoice")]
    [InlineData("Product")]
    public void Only_products_and_customers_are_loaded_from_a_file(string entity) => Assert.Null(ImportProfile.Find(entity));

    private static (JsonNode? Value, Error? Problem) Read(string type, string text) =>
        ImportCells.Read(
            new ImportField(new JsonObject { ["name"] = "x_field", ["type"] = type, ["label"] = new JsonObject { ["en"] = "F" } }, supported: true, textOnly: false),
            new ImportCell(ImportCellKind.Text, text),
            Manat);

    private static ImportFields Product(params JsonObject[] own)
    {
        var definition = (JsonObject)BaseDefinitions.Find("product")!.Node.DeepClone();
        foreach (var field in own)
        {
            definition["fields"]!.AsArray().Add(field);
        }

        var profile = ImportProfile.Find("product")!;
        return new ImportFields(profile.Require(definition), profile);
    }

    private static ImportField Field(ImportFields fields, string name) => fields.All.Single(field => field.Name == name);

    private static ImportCell[] Header(params string[] names) => [.. names.Select(name => new ImportCell(ImportCellKind.Text, name))];

    private static IEnumerable<string?> Bound(ImportFields fields, params string[] names)
    {
        var bound = fields.Bind(Header(names));
        Assert.True(bound.IsSuccess, bound.Error?.Message);
        return bound.Value.Select(field => field?.Name);
    }
}
