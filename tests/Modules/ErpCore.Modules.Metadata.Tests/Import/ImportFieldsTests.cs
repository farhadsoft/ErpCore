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

    /// <summary>What the files of other programs call the columns (ERPCO-957).</summary>
    [Theory]
    [InlineData("Malın kodu", "Adı", "Ölçü vahidi")]
    [InlineData("MƏHSUL KODU", "MALIN ADI", "ölçü vah")]
    [InlineData("Код товара", "Наименование", "Ед. изм")]
    [InlineData("Kod towaru", "Nazwa towaru", "J.m.")]
    public void A_header_is_also_read_by_what_other_programs_call_it(string code, string name, string unit) =>
        Assert.Equal(["code", "name", "unit"], Bound(Product(), code, name, unit));

    [Fact]
    public void A_customer_file_of_another_program_is_read_and_a_column_nobody_loads_is_still_refused()
    {
        var customer = new ImportFields((JsonObject)BaseDefinitions.Find("customer")!.Node.DeepClone(), ImportProfile.Find("customer")!);

        Assert.Equal(["name", "taxId", "phone", "email"], Bound(customer, "Alıcı", "VOEN", "Tel.", "E-mail"));
        Assert.Equal(
            ["Ünvan unknown", "Borc unknown"],
            Problems(customer.Bind(Header("Alıcı", "Ünvan", "Borc"))).Select(problem => $"{problem.Header} {problem.Problem}"));
    }

    [Theory]
    [InlineData("Təchizatçı")]
    [InlineData("TƏCHİZATÇININ ADI")]
    [InlineData("Malsatan")]
    [InlineData("Malsatanın adı")]
    [InlineData("Kontragent")]
    [InlineData("Поставщик")]
    [InlineData("Постачальник")]
    [InlineData("Dostawca")]
    [InlineData("Vendor")]
    public void A_supplier_file_of_another_program_is_read(string name)
    {
        var supplier = new ImportFields((JsonObject)BaseDefinitions.Find("supplier")!.Node.DeepClone(), ImportProfile.Find("supplier")!);

        Assert.Equal(["name", "taxId", "country", "kind", "phone", "email"], Bound(supplier, name, "VOEN", "Ölkə", "Növ", "Tel.", "E-mail"));
        Assert.Equal(["Borcumuz unknown"], Problems(supplier.Bind(Header(name, "Borcumuz"))).Select(problem => $"{problem.Header} {problem.Problem}"));
    }

    /// <summary>A price, a stock figure or a barcode has no field, so nothing takes it for one.</summary>
    [Theory]
    [InlineData("Barkod")]
    [InlineData("Satış qiyməti")]
    [InlineData("Alış qiyməti")]
    [InlineData("Qalıq")]
    [InlineData("Ölçü")]
    [InlineData("ƏDV")]
    // A percent of 0 does not say whether the product is taxed at zero, exempt or outside VAT.
    [InlineData("ƏDV %")]
    [InlineData("VAT %")]
    [InlineData("ПДВ %")]
    [InlineData("НДС %")]
    [InlineData("Ставка НДС")]
    [InlineData("Artikel")]
    public void A_column_whose_meaning_is_not_sure_is_unknown(string header) =>
        Assert.Equal(new ImportHeaderProblem(3, header, null, "unknown"), Assert.Single(Problems(Product().Bind(Header("Kod", "Ad", header)))));

    [Fact]
    public void Two_columns_for_one_field_are_refused_under_any_of_its_names() =>
        Assert.Equal(new ImportHeaderProblem(3, "Malın adı", "name", "repeated"), Assert.Single(Problems(Product().Bind(Header("Kod", "Ad", "Malın adı")))));

    /// <summary>The company's own field keeps its label, and the template still says what it said.</summary>
    [Fact]
    public void The_companys_own_label_wins_over_another_programs_word()
    {
        var fields = Product(new JsonObject
        {
            ["name"] = "x_category",
            ["type"] = "string",
            ["label"] = new JsonObject { ["en"] = "Kateqoriya" },
        });

        Assert.Equal(["code", "name", "x_category", "group"], Bound(fields, "Kod", "Ad", "Kateqoriya", "Malın qrupu"));
        Assert.Equal("Kateqoriya", fields.HeaderOf(Field(fields, "x_category"), "az"));
        Assert.Equal("Vahid", fields.HeaderOf(Field(fields, "unit"), "az"));
    }

    /// <summary>The mark is no field of a product's definition, so the record API goes on refusing it; only a file has the column.</summary>
    [Fact]
    public void A_product_file_has_the_series_mark_as_its_last_column_and_the_definition_has_not()
    {
        var definition = BaseDefinitions.Find("product")!.Node;
        var fields = Product();

        Assert.DoesNotContain(definition["fields"]!.AsArray(), field => (string?)field!["name"] == ImportProfile.KeptBySeries);
        Assert.Equal(ImportProfile.KeptBySeries, fields.Loadable.Last().Name);
        Assert.False(fields.RowNeeds(fields.Loadable.Last()));
        Assert.Equal(
            ["code", "name", ImportProfile.KeptBySeries],
            Bound(fields, "Kod", "Ad", "Seriya üzrə uçot"));
        Assert.Equal(["code", "name", ImportProfile.KeptBySeries], Bound(fields, "Код", "Назва", "Учет по сериям"));
    }

    /// <summary>No word means two columns, or two units.</summary>
    [Theory]
    [InlineData("product")]
    [InlineData("customer")]
    [InlineData("supplier")]
    public void Every_word_of_another_program_means_one_thing(string entity)
    {
        var profile = ImportProfile.Find(entity)!;
        var fields = new ImportFields(profile.Require((JsonObject)BaseDefinitions.Find(entity)!.Node), profile);
        ImportName[] names = [.. fields.All.Select(field => new ImportName(field.Name, field.Labels) { Others = profile.ColumnWords.GetValueOrDefault(field.Name) ?? [] })];

        Assert.All(names, name => Assert.All(name.Others, word => Assert.Equal([name.Name], ImportName.Find(word, names))));
        Assert.All(fields.All, field => Assert.All(
            field.Options, option => Assert.All(option.Others, word => Assert.Equal([option.Name], ImportName.Find(word, field.Options)))));
        Assert.All(profile.ColumnWords.Keys, name => Assert.True(Field(fields, name).IsSupported));
        Assert.All(profile.ChoiceWords, choice => Assert.All(choice.Value.Keys, value => Assert.Contains(Field(fields, choice.Key).Options, option => option.Name == value)));
    }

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
        var error = Product().Bind(Header("Qiymət", "name", "Ad", "Aktiv")).Error!;

        Assert.Equal("metadata.import_header_invalid", error.Code);
        Assert.Equal(
            [
                new ImportHeaderProblem(1, "Qiymət", null, "unknown"),
                new ImportHeaderProblem(3, "Ad", "name", "repeated"),
                new ImportHeaderProblem(4, "Aktiv", "isActive", "unsupported"),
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
    [InlineData("BƏLİ", true)]
    [InlineData("Так", true)]
    [InlineData("tak", true)]
    [InlineData("да", true)]
    [InlineData("ні", false)]
    [InlineData("Nie", false)]
    [InlineData("нет", false)]
    [InlineData("xeyr", false)]
    [InlineData("0", false)]
    public void Yes_and_no_are_read(string typed, bool expected) => Assert.Equal(expected, (bool?)Read("boolean", typed).Value);

    [Fact]
    public void Any_other_word_for_yes_is_passed_on_to_be_refused() => Assert.Equal("hə", (string?)Read("boolean", "hə").Value);

    [Theory]
    [InlineData("Ədəd", "C62")]
    [InlineData("kiloqram", "KGM")]
    [InlineData("mtr", "MTR")]
    [InlineData("əd", "C62")]
    [InlineData("ƏD.", "C62")]
    [InlineData("шт.", "C62")]
    [InlineData("kq", "KGM")]
    [InlineData("qr", "GRM")]
    [InlineData("lt", "LTR")]
    [InlineData("m", "MTR")]
    [InlineData("m2", "MTK")]
    [InlineData("km", "KMT")]
    [InlineData("час", "HUR")]
    [InlineData("vedrə", "vedrə")]
    // An hour in Ukrainian and a year in Russian; a gram and a Polish quintal.
    [InlineData("год", "год")]
    [InlineData("q", "q")]
    [InlineData("qutu", "XBX")]
    [InlineData("Qutu.", "XBX")]
    [InlineData("box", "XBX")]
    [InlineData("кор.", "XBX")]
    [InlineData("коробка", "XBX")]
    [InlineData("paket", "XPK")]
    [InlineData("PAKET", "XPK")]
    [InlineData("pack", "XPK")]
    [InlineData("уп.", "XPK")]
    [InlineData("упаковка", "XPK")]
    [InlineData("упаков", "XPK")]
    [InlineData("упаков.", "XPK")]
    [InlineData("рул.", "XRO")]
    [InlineData("рулон", "XRO")]
    [InlineData("rulon", "XRO")]
    [InlineData("Roll", "XRO")]
    [InlineData("rolka", "XRO")]
    [InlineData("opakowanie", "XPK")]
    // The short words an invoice prints are read back.
    [InlineData("pud.", "XBX")]
    [InlineData("opak.", "XPK")]
    [InlineData("Pck.", "XPK")]
    // A dot after the whole word does no harm.
    [InlineData("Box.", "XBX")]
    [InlineData("Paket.", "XPK")]
    [InlineData("Pack.", "XPK")]
    [InlineData("xbx", "XBX")]
    // A carton and a crate have codes of their own, so they are not guessed to be a box.
    [InlineData("karton", "karton")]
    [InlineData("ящик", "ящик")]
    [InlineData(".", ".")]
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
    [InlineData(ImportCellKind.Number, true)]
    [InlineData(ImportCellKind.Date, false)]
    public void A_code_that_would_be_stored_without_its_zeros_is_refused_with_the_reason(ImportCellKind kind, bool zeros) =>
        Assert.Equal(
            zeros,
            ImportCells.Read(Field(Product(), "code"), new ImportCell(kind, "7"), Manat).Problem!.Message
                .Contains("loses the zeros it starts with", StringComparison.Ordinal));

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
    [InlineData("employee")]
    [InlineData("invoice")]
    [InlineData("Product")]
    public void Only_products_customers_and_suppliers_are_loaded_from_a_file(string entity) => Assert.Null(ImportProfile.Find(entity));

    /// <summary>What a person says about a column comes before what its header says (ERPCO-960).</summary>
    [Fact]
    public void A_column_is_what_it_was_said_to_be_and_one_that_is_not_loaded_is_nothing()
    {
        var bound = Product().Bind(Header("Barkod", "Ad", "Artikul", "Rəng"), Said("1:code,3:-,4:-,6:unit"), width: 6);

        Assert.True(bound.IsSuccess, bound.Error?.Message);
        Assert.Equal(["code", "name", null, null, null, "unit"], bound.Value.Select(field => field?.Name));
    }

    [Theory]
    [InlineData("1:code,2:name,3:code", "repeated")]
    [InlineData("3:barcode", "unknown")]
    [InlineData("3:isActive", "unsupported")]
    public void A_column_said_to_be_what_it_cannot_be_is_refused(string columns, string problem)
    {
        var refused = Assert.Single(Problems(Product().Bind(Header("Kod", "Ad", "X"), Said(columns))));

        Assert.Equal((3, "X", problem), (refused.Column, refused.Header, refused.Problem));
    }

    /// <summary>The person chose the third column, so the one whose header says the same is the one to leave out.</summary>
    [Fact]
    public void A_chosen_column_comes_before_an_earlier_one_whose_header_says_the_same()
    {
        var refused = Assert.Single(Problems(Product().Bind(Header("Kod", "Ad", "Artikul"), Said("3:code"))));
        Assert.Equal((1, "Kod", "repeated"), (refused.Column, refused.Header, refused.Problem));

        var bound = Product().Bind(Header("Kod", "Ad", "Artikul"), Said("1:-,3:code"));
        Assert.Equal([null, "name", "code"], bound.Value.Select(field => field?.Name));
    }

    [Fact]
    public void A_word_means_what_it_was_said_to_mean_before_what_it_usually_means()
    {
        var unit = Field(Product(), "unit");

        Assert.Equal("SET", (string?)ImportCells.Read(unit, new ImportCell(ImportCellKind.Text, "QUTU"), Manat, Said(null, "unit:SET:qutu")).Value);
        Assert.Equal("KGM", (string?)ImportCells.Read(unit, new ImportCell(ImportCellKind.Text, "pcs"), Manat, Said(null, "unit:KGM:pcs")).Value);
    }

    [Theory]
    [InlineData("unit:box:qutu")]
    [InlineData("size:C62:qutu")]
    public void A_word_cannot_be_given_a_value_its_field_does_not_have(string word)
    {
        var refused = Product().Bind(Header("Kod", "Ad"), Said(null, word, "unit:C62:pcs")).Error!;

        Assert.Equal("metadata.import_choice_invalid", refused.Code);
        Assert.Contains($"choices: {word}.", refused.Message, StringComparison.Ordinal);
    }

    private static ImportChoice Said(string? columns, params string[] words) => ImportChoice.Parse(columns, words).Value;

    private static (JsonNode? Value, Error? Problem) Read(string type, string text) =>
        ImportCells.Read(
            new ImportField(new JsonObject { ["name"] = "x_field", ["type"] = type, ["label"] = new JsonObject { ["en"] = "F" } }, supported: true, textOnly: false),
            new ImportCell(ImportCellKind.Text, text),
            Manat);

    private static List<ImportHeaderProblem> Problems(Result<IReadOnlyList<ImportField?>> bound) =>
        Assert.IsType<List<ImportHeaderProblem>>(bound.Error!.Extensions!["columns"]);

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
