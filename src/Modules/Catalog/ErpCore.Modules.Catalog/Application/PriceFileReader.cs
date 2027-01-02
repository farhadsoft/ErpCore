using System.Text.Json.Serialization;
using ErpCore.Infrastructure.Export;
using ErpCore.Infrastructure.Import;
using ErpCore.Modules.Catalog.Domain;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Application;

/// <summary>
/// What a price file says: the column <c>Kod</c>, an optional <c>Ad</c> that is not read, and one column per price type, named as the
/// type is. An empty cell changes nothing and a row without a price is left out. Every other column is refused, never dropped: a
/// column that is guessed or ignored gives wrong prices. The first two are also read under the names other programs give them, unless a
/// price type is called that.
/// </summary>
internal static class PriceFileReader
{
    public const string CodeColumn = "Kod";

    public const string NameColumn = "Ad";

    /// <summary>The decimals a price may hold.</summary>
    private const int PriceDecimals = 4;

    /// <summary>The largest upload; <see cref="Limits"/> bounds what it unpacks to.</summary>
    public const int MaxBytes = 2 * 1024 * 1024;

    /// <summary>The rows are the price document's own limit; its limits on price types and prices are checked when the draft is made.</summary>
    public static readonly ImportLimits Limits = new(
        Rows: 5_000,
        Columns: 50,
        CellLength: 1_000,
        ZipEntries: 200,
        UnpackedBytes: 10 * 1024 * 1024);

    /// <summary>The rows that hold a price or something wrong, or the refusal of the header, which names every wrong column.</summary>
    public static Result<PriceFile> Read(ImportSheet sheet, IReadOnlyList<PriceFileList> lists, ImportChoice? choice = null)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(lists);
        choice ??= ImportChoice.None;
        var matches = Match(sheet, lists, choice);
        var bound = Bind(matches, sheet.HeaderRow);
        if (bound.IsFailure)
        {
            return Result.Failure<PriceFile>(bound.Error!);
        }

        var (code, priceColumns, skipped) = bound.Value;
        var name = matches.FirstOrDefault(match => match.Bound == NameColumn)?.Index;
        sheet = ImportTotals.Without(sheet, matches, CodeColumn, choice);
        var rows = new List<PriceFileRow>();
        foreach (var cells in sheet.Rows)
        {
            var row = new PriceFileRow(cells.Number);
            if (name is { } named && ImportCellRules.Typed(cells[named].Text) is { Length: > 0 } written)
            {
                row.Name = written;
            }

            for (var index = 0; index < cells.Cells.Count; index++)
            {
                if (index == code || skipped.Contains(index) || cells[index].IsEmpty)
                {
                    continue;
                }

                if (priceColumns.TryGetValue(index, out var list))
                {
                    ReadPrice(row, list, index + 1, cells[index]);
                }
                else
                {
                    row.Refuse(index + 1, ImportCellRules.WithoutHeader, cells[index]);
                }
            }

            if (row.Prices.Count == 0 && row.Errors.Count == 0)
            {
                continue;
            }

            ReadCode(row, code + 1, cells[code]);
            // A column is named by what its header says, as the person sees it in the file (ERPCO-1120).
            for (var index = 0; index < row.Errors.Count; index++)
            {
                if (row.Errors[index].Column is { } column && column <= sheet.Header.Count
                    && ImportCellRules.Typed(sheet.Header[column - 1].Text) is { Length: > 0 } header)
                {
                    row.Errors[index] = row.Errors[index] with { Header = header };
                }
            }

            rows.Add(row);
        }

        // In the order of the file's columns, which is the order of the draft's.
        return Result.Success(new PriceFile([.. priceColumns.OrderBy(column => column.Key).Select(column => column.Value)], rows)
        {
            HeaderRow = sheet.HeaderRow,
            Totals = sheet.LeftOut,
        });
    }

    /// <summary>Whether a price type of this name would be taken for one of the file's own two columns (ERPCO-704).</summary>
    public static bool IsOwnColumn(string name)
    {
        var folded = ImportText.Fold(name);
        return folded == ImportText.Fold(CodeColumn) || folded == ImportText.Fold(NameColumn);
    }

    /// <summary>Whether one header cell could mean either price type: each name as it is or as the download writes it.</summary>
    public static bool SameColumn(string first, string second) => Written(first).Intersect(Written(second)).Any();

    private static string[] Written(string name) => [ImportText.Fold(name), ImportText.Fold(CellSanitizer.Text(name))];

    private static void ReadCode(PriceFileRow row, int column, ImportCell cell)
    {
        if (ImportCellRules.Unreadable(cell) is { } unreadable)
        {
            row.Refuse(column, unreadable, cell);
        }
        else if (cell.IsEmpty)
        {
            row.Refuse(column, new Error("catalog.price_file.code_required", "The row has a price but no product code."), cell);
        }
        else if (ImportCellRules.CodeText(cell) is { } code)
        {
            row.Code = code;
            row.IsCodeNumber = cell.Kind == ImportCellKind.Number;
        }
        else
        {
            row.Refuse(column, ImportCellRules.NotText, cell);
        }
    }

    private static void ReadPrice(PriceFileRow row, Guid list, int column, ImportCell cell)
    {
        row.PriceCells.Add(list);
        if (ImportCellRules.Unreadable(cell) is { } unreadable)
        {
            row.Refuse(column, unreadable, cell);
            return;
        }

        // "1.200" is twelve hundred in one spreadsheet and one and two tenths in another (decisions 158 and 217): neither is
        // guessed. The message quotes nothing, as no message about a price does.
        if (cell.Kind == ImportCellKind.Text && DecimalText.TwoReadings(cell.Text, PriceDecimals) is { } meant)
        {
            row.Refuse(column, new Error(
                "catalog.price_file.price_ambiguous",
                "One point or comma with exactly three digits after it can be read two ways, a thousand or a fraction, so it is "
                + "not guessed. Write the price without the mark, or as a fraction with two or four decimals."), cell, meant);
            return;
        }

        var text = cell.Kind == ImportCellKind.Text ? ImportCellRules.DecimalPoint(cell.Text) : cell.Text;
        if (cell.Kind is ImportCellKind.Text or ImportCellKind.Number && PriceValue.TryParse(text, out var price))
        {
            row.Prices.Add((list, price));
        }
        else
        {
            row.Refuse(column, new Error(
                "catalog.price_file.price_invalid",
                "A price is a number from 0 to 99999999999999.9999 with at most 4 decimals."), cell);
        }
    }

    /// <summary>
    /// The field of every column, wrong ones included: <see cref="CodeColumn"/>, <see cref="NameColumn"/> or the id of a price type.
    /// </summary>
    public static IReadOnlyList<ImportMatch> Match(ImportSheet sheet, IReadOnlyList<PriceFileList> lists, ImportChoice choice)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(lists);
        return ImportMatch.Of(
            sheet.Header,
            ImportMatch.WidthOf(sheet),
            choice,
            cell => ByHeader(cell, lists),
            field => Takes(field, lists) ? null : "unknown");
    }

    /// <summary>Whether the cell is a column name of a price file, or one that another load takes.</summary>
    public static bool IsColumn(ImportCell cell, IReadOnlyList<PriceFileList> lists) =>
        ByHeader(cell, lists).Problem != "unknown" || ImportWords.IsArticle(cell.Text) || ImportWords.Elsewhere(cell.Text).Count > 0;

    /// <summary>
    /// The matches with what a person is asked to confirm. A price of another program does not say whether VAT is in it, so it is
    /// proposed for the company's own price type and never read as one by its name.
    /// </summary>
    public static IReadOnlyList<ImportMatch> Suggest(
        IReadOnlyList<ImportMatch> matches, IReadOnlyList<PriceFileList> lists, ImportChoice choice) =>
        ImportSuggestion.Of(matches, choice, (header, readAs) =>
        {
            if (readAs is not null)
            {
                return null;
            }

            var kind = ImportWords.IsPurchasePrice(header) ? StandardPriceKinds.Cost
                : ImportWords.IsSalePrice(header) ? StandardPriceKinds.Sale
                : ImportWords.IsWholesalePrice(header) ? StandardPriceKinds.Wholesale
                : null;
            return ImportWords.IsArticle(header) ? CodeColumn
                : kind is not null && lists.FirstOrDefault(list => list.StandardKind == kind) is { } list ? FieldOf(list)
                : null;
        });

    /// <summary>What was said about the file, and for the rest what the company chose for an earlier one.</summary>
    public static ImportChoice Complete(ImportMemory memory, ImportSheet sheet, ImportChoice said, IReadOnlyList<PriceFileList> lists)
    {
        ArgumentNullException.ThrowIfNull(memory);
        return memory.Complete(sheet, said, cell => NamedBy(cell, lists), field => Takes(field, lists));
    }

    /// <summary>
    /// What of the choices is worth keeping for the next file. A caller who may not see costs does not say what a purchase price is for
    /// everybody after them.
    /// </summary>
    /// <param name="memory">What the company chose before.</param>
    /// <param name="sheet">The file.</param>
    /// <param name="said">What came with the request, not completed.</param>
    /// <param name="lists">The price types the caller may see.</param>
    /// <param name="hiddenCosts">The names of the cost price types, whatever the company calls them; null for a caller who sees them.</param>
    public static IReadOnlyList<ImportRemembered> New(
        ImportMemory memory, ImportSheet sheet, ImportChoice said, IReadOnlyList<PriceFileList> lists, IReadOnlyList<string>? hiddenCosts)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(sheet);
        if (hiddenCosts is null)
        {
            return memory.New(sheet, said, cell => NamedBy(cell, lists), field => Takes(field, lists));
        }

        var purchase = sheet.Header
            .Where(cell => ImportWords.IsPurchasePrice(ImportText.Fold(cell.Text)) || hiddenCosts.Any(name => SameColumn(name, cell.Text)))
            .Select(cell => ImportRemembered.MarkOf(cell.Text))
            .ToHashSet(StringComparer.Ordinal);
        return [.. memory.New(sheet, said, cell => NamedBy(cell, lists), field => Takes(field, lists), keepsHidden: true)
            .Where(kept => kept.Field.Length > 0 || !purchase.Contains(kept.Mark))];
    }

    /// <summary>One of the file's own two columns in the caller's language.</summary>
    public static string Label(string column, string? language) => (column, ImportTemplateTexts.For(language).Language) switch
    {
        (CodeColumn, "uk") => "Код",
        (CodeColumn, "en") => "Code",
        (NameColumn, "en") => "Name",
        (NameColumn, "uk") => "Назва",
        (NameColumn, "pl") => "Nazwa",
        _ => column,
    };

    /// <summary>What a price type is called when a column is matched to it: names may repeat, an id does not.</summary>
    public static string FieldOf(PriceFileList list) => list.Id.ToString();

    private static bool Takes(string field, IReadOnlyList<PriceFileList> lists) =>
        field is CodeColumn or NameColumn || lists.Any(list => FieldOf(list) == field);

    private static string? NamedBy(ImportCell cell, IReadOnlyList<PriceFileList> lists) =>
        ByHeader(cell, lists) is (var field, null) ? field : null;

    private static (string? Field, string? Problem) ByHeader(ImportCell cell, IReadOnlyList<PriceFileList> lists)
    {
        // A price type's name is matched as it is, or as the download writes it when a spreadsheet could take it for a formula.
        var named = lists
            .Where(list => list.Name == cell.Text || CellSanitizer.Text(list.Name) == cell.Text)
            .ToList();
        var folded = ImportText.Fold(cell.Text);
        var reserved = folded == ImportText.Fold(CodeColumn) ? CodeColumn
            : folded == ImportText.Fold(NameColumn) ? NameColumn
            : named.Count > 0 ? null
            : ImportName.IsOneOf(cell.Text, ImportWords.ProductCode) ? CodeColumn
            : ImportName.IsOneOf(cell.Text, ImportWords.ProductName) ? NameColumn
            : null;
        return (reserved, named) switch
        {
            (not null, { Count: > 0 }) => (reserved, "ambiguous"),
            (not null, _) => (reserved, null),
            (_, [var only]) => (FieldOf(only), null),
            _ => (null, named.Count == 0 ? "unknown" : "ambiguous"),
        };
    }

    private static Result<(int Code, Dictionary<int, Guid> Prices, HashSet<int> Skipped)> Bind(
        IReadOnlyList<ImportMatch> matches, int headerRow)
    {
        // A price type is named by its header; only the file's own two columns are named by their field.
        List<ImportHeaderProblem> problems = [.. matches
            .Where(match => match.Problem is not null)
            .Select(ImportHeaderProblem.Of)
            .Select(problem => problem.Field is CodeColumn or NameColumn ? problem : problem with { Field = null })];
        var code = matches.FirstOrDefault(match => match.Bound == CodeColumn);
        if (code is null && !problems.Any(problem => problem.Field == CodeColumn))
        {
            problems.Add(new ImportHeaderProblem(null, null, CodeColumn, "missing"));
        }

        return problems.Count == 0
            ? Result.Success((
                code!.Index,
                matches.Where(match => match.Bound is not (null or CodeColumn or NameColumn)).ToDictionary(match => match.Index, match => Guid.Parse(match.Bound!)),
                matches.Where(match => match.IsLeftOut || match.Bound == NameColumn).Select(match => match.Index).ToHashSet()))
            : Result.Failure<(int, Dictionary<int, Guid>, HashSet<int>)>(ImportHeaderProblem.Refusal(problems, headerRow));
    }
}

/// <summary>A price type the caller may name in a file; <c>StandardKind</c> says which of the program's own three it is.</summary>
internal sealed record PriceFileList(Guid Id, string Name, string? StandardKind = null);

/// <summary>The price columns of a file in its order, and its rows that hold a price or something wrong.</summary>
internal sealed record PriceFile(IReadOnlyList<Guid> Lists, IReadOnlyList<PriceFileRow> Rows)
{
    /// <summary>The row the column names were read from.</summary>
    public int HeaderRow { get; init; } = 1;

    /// <summary>The total rows of the file that were left out.</summary>
    public IReadOnlyList<ImportTotalRow> Totals { get; init; } = [];

    /// <summary>Whether a column was read as the company chose it for an earlier file.</summary>
    public bool Remembered { get; init; }
}

internal sealed class PriceFileRow(int number)
{
    public int Number { get; } = number;

    public string? Code { get; set; }

    /// <summary>The product's name: the company's own once the code is found, before that what the file's <c>Ad</c> says.</summary>
    public string? Name { get; set; }

    /// <summary>The code was a number in the spreadsheet, so it may have lost the zeros it starts with.</summary>
    public bool IsCodeNumber { get; set; }

    public List<(Guid List, decimal Price)> Prices { get; } = [];

    /// <summary>The price type of every price cell that holds something, whether it was read as a price or not.</summary>
    public List<Guid> PriceCells { get; } = [];

    public List<PriceFileRowError> Errors { get; } = [];

    public void Refuse(int column, Error error, ImportCell cell, IReadOnlyList<string>? meant = null) =>
        Errors.Add(new PriceFileRowError(column, error.Code, error.Message, Typed: ImportCellRules.Typed(cell.Text), Meant: meant));
}

/// <summary>
/// One problem of a row, with the column it is in, that column's header and what the cell holds. A message never quotes a price; <c>Typed</c> does, from a
/// column of a price type the caller may see, and <see cref="WithoutCost"/> drops the cell of a column that has no name. <c>Meant</c> holds what to
/// write in place of a price with two readings, or the company's codes that the cell may have held before a spreadsheet dropped
/// their zeros.
/// </summary>
internal sealed record PriceFileRowError(
    int? Column,
    string Code,
    string Message,
    IReadOnlyList<int>? Rows = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Typed = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Meant = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Header = null)
{
    /// <summary>The same fault without what may be a cost: nothing says what a cell under no column name holds.</summary>
    public PriceFileRowError WithoutCost() => Code == ImportCellRules.WithoutHeader.Code ? this with { Typed = null } : this;
}
