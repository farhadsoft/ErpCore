using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Import;
using ErpCore.Modules.Metadata.Application;
using ErpCore.Modules.Metadata.Application.Import;

namespace ErpCore.Modules.Metadata.Tests.Import;

/// <summary>What a company chose for an earlier file (ERPCO-996): it fills in what nobody said, and never wins over what somebody did.</summary>
public sealed class ImportMemoryTests
{
    private static readonly string[] Fields = ["code", "name", "unit", "cost"];

    [Fact]
    public void A_remembered_column_is_read_as_before_whatever_the_case_of_its_header()
    {
        var choice = Complete(Memory(("Artikul", "code"), ("Barkod", "-")), ["ARTİKUL", "barkod", "Rəng"]);

        Assert.True(choice.Remembers);
        Assert.Equal(["code", "-", null], Columns(choice, 3));
    }

    [Fact]
    public void What_is_said_with_the_file_wins_and_nothing_remembered_changes_nothing()
    {
        Assert.Equal(["name"], Columns(Complete(Memory(("Artikul", "code")), ["Artikul"], "1:name"), 1));

        var said = ImportChoice.Parse("1:code", null).Value;
        Assert.Same(said, ImportMemory.Empty.Complete(Sheet(["Artikul"]), said, _ => null, Fields.Contains));
        Assert.False(said.Remembers);
    }

    /// <summary>The next file has a real code column, so its article is no code any more.</summary>
    [Fact]
    public void A_remembered_field_gives_way_to_the_column_that_is_it_by_name_or_by_choice()
    {
        var memory = Memory(("Artikul", "code"));

        Assert.Equal([null, null], Columns(Complete(memory, ["Artikul", "code"]), 2));
        Assert.Equal([null, "code"], Columns(Complete(memory, ["Artikul", "X"], "2:code"), 2));
        Assert.Equal([null, null], Columns(Complete(Memory(("Artikul", "code"), ("Nömrə", "code")), ["Artikul", "Nömrə"]), 2));
    }

    [Fact]
    public void A_field_that_is_gone_and_a_header_written_twice_are_not_filled_in()
    {
        Assert.False(Complete(Memory(("Qiymət", "deleted")), ["Qiymət"]).Remembers);
        Assert.False(Complete(Memory(("Artikul", "code")), ["Artikul", "artikul"]).Remembers);
    }

    [Fact]
    public void Only_what_is_new_is_kept()
    {
        var kept = New(Memory(("Artikul", "code"), ("Barkod", "-")), ["Artikul", "Barkod", "name", "Rəng", "Vahid"], "1:code,2:unit,3:name,4:-,5:cost");

        Assert.Equal([Kept("barkod", "unit"), Kept("rəng", "-"), Kept("vahid", "cost")], kept);
    }

    /// <summary>A wrongly picked row heads the columns with figures and codes; neither is a name to know again.</summary>
    [Fact]
    public void A_header_that_is_no_name_is_not_kept() =>
        Assert.Empty(New(ImportMemory.Empty, ["125,50", "-A1", new string('a', ImportMemory.MaxText + 1), "X", "x"], "1:code,2:name,3:unit,4:cost,5:-"));

    /// <summary>A row of goods or customers picked as the header row reads like column names; none of its texts may be kept (ERPCO-1056).</summary>
    [Fact]
    public void Nothing_of_a_row_of_data_picked_as_the_header_row_is_kept_as_written()
    {
        var kept = ImportMemory.Empty.New(
            Sheet(["Aysel Quliyeva", "aysel@example.com"]), Said("1:name,2:code"), ByHeader, Fields.Contains);

        Assert.Equal(2, kept.Count);
        Assert.DoesNotContain(kept, choice => choice.Mark.Contains("aysel", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A colleague who may not see costs leaves the column out; the accountant's file must not lose its costs for it.</summary>
    [Fact]
    public void A_caller_who_does_not_see_a_field_does_not_change_what_is_remembered_of_it()
    {
        static bool Seen(string field) => field is not "cost" && Fields.Contains(field);
        var memory = Memory(("Alış", "cost"));

        Assert.Empty(memory.New(Sheet(["Alış", "Maya"]), Said("1:-,2:-"), _ => null, Seen, keepsHidden: true));
        Assert.Empty(memory.New(Sheet(["Alış"]), Said("1:name"), _ => null, Seen, keepsHidden: true));
        Assert.Equal("name", Assert.Single(memory.New(Sheet(["Ad"]), Said("1:name"), _ => null, Seen, keepsHidden: true)).Value);
    }

    [Fact]
    public void A_word_is_remembered_for_its_field_while_the_field_has_the_value()
    {
        var fields = Product();
        ImportMemory memory = new([new("unit", ImportRemembered.MarkOf("Bağlama"), "SET"), new("unit", ImportRemembered.MarkOf("Vedrə"), "gone"), new("unit", ImportRemembered.MarkOf("Qutu"), "SET")]);

        var choice = fields.Complete(memory, Sheet(["Kod", "Ad", "Vahid"], "A", "Kabel", "BAĞLAMA", "vedrə"), ImportChoice.None);

        Assert.Equal(("SET", null, null), (choice.Word("unit", "bağlama"), choice.Word("unit", "vedrə"), choice.Word("unit", "qutu")));
        var kept = fields.New(memory, Sheet(["Kod"]), ImportChoice.Parse(null, ["unit:SET:Bağlama", "unit:C62:Qutu"]).Value);
        Assert.Equal(new ImportRemembered("unit", ImportRemembered.MarkOf("Qutu"), "C62"), Assert.Single(kept));
    }

    /// <summary>The names of walk problem 2: the old program's article is the code of its goods, but only a person can say so.</summary>
    [Theory]
    [InlineData("Artikul,Nomenklatura,Qrup adı", "code suggested|name |group ")]
    [InlineData("Kod,Nomenklatura,Artikul", "code |name |article ")]
    [InlineData("Артикул,Номенклатура,Название группы", "code suggested|name |group ")]
    public void An_article_is_suggested_for_the_code_where_no_column_is_the_code(string header, string expected)
    {
        var fields = Product();
        var cells = Cells(header.Split(','));

        var matches = fields.Suggest(fields.Match(cells, ImportChoice.None, cells.Length), ImportChoice.None);

        Assert.Equal(expected, string.Join('|', matches.Select(match => $"{match.Field} {match.Problem}")));
    }

    [Fact]
    public void A_suggestion_is_never_read_by_itself() =>
        Assert.True(Product().Bind(Cells("Artikul", "Ad"), ImportChoice.None, 2).IsFailure);

    private static ImportMemory Memory(params (string Header, string Value)[] columns) =>
        new(columns.Select(column => new ImportRemembered(string.Empty, ImportRemembered.MarkOf(column.Header), column.Value)));

    private static ImportChoice Complete(ImportMemory memory, string[] header, string? said = null) =>
        memory.Complete(Sheet(header), Said(said), ByHeader, Fields.Contains);

    private static IEnumerable<string> New(ImportMemory memory, string[] header, string said) =>
        memory.New(Sheet(header), Said(said), ByHeader, Fields.Contains).Select(choice => $"{choice.Mark} {choice.Value}");

    private static string Kept(string text, string value) => $"{ImportRemembered.MarkOf(text)} {value}";

    private static string? ByHeader(ImportCell cell) => Fields.Contains(cell.Text) ? cell.Text : null;

    private static ImportChoice Said(string? columns) => ImportChoice.Parse(columns, null).Value;

    private static IEnumerable<string?> Columns(ImportChoice choice, int count) => Enumerable.Range(0, count).Select(choice.Column);

    private static ImportCell[] Cells(params string[] texts) => [.. texts.Select(text => new ImportCell(ImportCellKind.Text, text))];

    private static ImportSheet Sheet(string[] header, params string[] cells) =>
        new(Cells(header), cells.Length == 0 ? [] : [new ImportRow(2, Cells(cells))]);

    private static ImportFields Product()
    {
        var profile = ImportProfile.Find("product")!;
        return new ImportFields(profile.Require((JsonObject)BaseDefinitions.Find("product")!.Node.DeepClone()), profile);
    }
}
