using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ErpCore.Infrastructure.Export;
using ErpCore.Infrastructure.Import;
using ErpCore.Modules.Catalog.Domain;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Application;

/// <summary>
/// What a price file says: the column <c>Kod</c>, an optional <c>Ad</c> that is not read, and one column per price type, named as the
/// type is. An empty cell changes nothing and a row without a price is left out. Every other column is refused, never dropped: a
/// column that is guessed or ignored gives wrong prices.
/// </summary>
internal static partial class PriceFileReader
{
    public const string CodeColumn = "Kod";

    public const string NameColumn = "Ad";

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
    public static Result<PriceFile> Read(ImportSheet sheet, IReadOnlyList<PriceFileList> lists)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(lists);
        var bound = Bind(sheet.Header, lists);
        if (bound.IsFailure)
        {
            return Result.Failure<PriceFile>(bound.Error!);
        }

        var (code, priceColumns, skipped) = bound.Value;
        var rows = new List<PriceFileRow>();
        foreach (var cells in sheet.Rows)
        {
            var row = new PriceFileRow(cells.Number);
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
            rows.Add(row);
        }

        // In the order of the file's columns, which is the order of the draft's.
        return Result.Success(new PriceFile([.. priceColumns.OrderBy(column => column.Key).Select(column => column.Value)], rows));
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
        else if (cell.Kind != ImportCellKind.Text)
        {
            row.Refuse(column, ImportCellRules.NotText, cell);
        }
        else
        {
            row.Code = cell.Text;
        }
    }

    private static void ReadPrice(PriceFileRow row, Guid list, int column, ImportCell cell)
    {
        if (ImportCellRules.Unreadable(cell) is { } unreadable)
        {
            row.Refuse(column, unreadable, cell);
            return;
        }

        // "1,200" is twelve hundred in one spreadsheet and one and two tenths in another (decision 158): neither is guessed.
        if (cell.Kind == ImportCellKind.Text && ThousandsOrDecimal().IsMatch(cell.Text))
        {
            row.Refuse(column, new Error(
                "catalog.price_file.price_ambiguous",
                "A comma before exactly three digits can be read two ways: for one thousand two hundred write 1200, "
                + "for one and two tenths write 1,20."), cell);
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

    [GeneratedRegex(@"^[1-9][0-9]{0,2},[0-9]{3}\z")]
    private static partial Regex ThousandsOrDecimal();

    private static Result<(int Code, Dictionary<int, Guid> Prices, HashSet<int> Skipped)> Bind(
        IReadOnlyList<ImportCell> header,
        IReadOnlyList<PriceFileList> lists)
    {
        int? code = null;
        int? name = null;
        var prices = new Dictionary<int, Guid>();
        var problems = new List<ImportHeaderProblem>();
        foreach (var (index, cell) in header.Index())
        {
            if (cell.IsEmpty)
            {
                continue;
            }

            // A price type's name is matched as it is, or as the download writes it when a spreadsheet could take it for a formula.
            var named = lists
                .Where(list => list.Name == cell.Text || CellSanitizer.Text(list.Name) == cell.Text)
                .ToList();
            var folded = ImportText.Fold(cell.Text);
            var reserved = folded == ImportText.Fold(CodeColumn) ? CodeColumn
                : folded == ImportText.Fold(NameColumn) ? NameColumn
                : null;
            string? problem = null;
            if (reserved is not null && named.Count > 0)
            {
                problem = "ambiguous";
            }
            else if (reserved == CodeColumn)
            {
                problem = code is null ? null : "repeated";
                code ??= index;
            }
            else if (reserved == NameColumn)
            {
                problem = name is null ? null : "repeated";
                name ??= index;
            }
            else if (named.Count != 1)
            {
                problem = named.Count == 0 ? "unknown" : "ambiguous";
            }
            else if (prices.ContainsValue(named[0].Id))
            {
                problem = "repeated";
            }
            else
            {
                prices[index] = named[0].Id;
            }

            if (problem is not null)
            {
                problems.Add(new ImportHeaderProblem(index + 1, cell.Text, reserved, problem));
            }
        }

        if (code is null && !problems.Any(problem => problem.Field == CodeColumn))
        {
            problems.Add(new ImportHeaderProblem(null, null, CodeColumn, "missing"));
        }

        return problems.Count == 0
            ? Result.Success((code!.Value, prices, name is { } column ? new HashSet<int> { column } : []))
            : Result.Failure<(int, Dictionary<int, Guid>, HashSet<int>)>(ImportHeaderProblem.Refusal(problems));
    }
}

/// <summary>A price type the caller may name in a file.</summary>
internal sealed record PriceFileList(Guid Id, string Name);

/// <summary>The price columns of a file in its order, and its rows that hold a price or something wrong.</summary>
internal sealed record PriceFile(IReadOnlyList<Guid> Lists, IReadOnlyList<PriceFileRow> Rows);

internal sealed class PriceFileRow(int number)
{
    public int Number { get; } = number;

    public string? Code { get; set; }

    public List<(Guid List, decimal Price)> Prices { get; } = [];

    public List<PriceFileRowError> Errors { get; } = [];

    public void Refuse(int column, Error error, ImportCell cell) =>
        Errors.Add(new PriceFileRowError(column, error.Code, error.Message, Typed: ImportCellRules.Typed(cell.Text)));
}

/// <summary>
/// One problem of a row, with the column it is in and what the cell holds. A message never quotes a price; <c>Typed</c> does, from a
/// column of a price type the caller may see, and <see cref="WithoutCost"/> drops the cell of a column that has no name.
/// </summary>
internal sealed record PriceFileRowError(
    int? Column,
    string Code,
    string Message,
    IReadOnlyList<int>? Rows = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Typed = null)
{
    /// <summary>The same fault without what may be a cost: nothing says what a cell under no column name holds.</summary>
    public PriceFileRowError WithoutCost() => Code == ImportCellRules.WithoutHeader.Code ? this with { Typed = null } : this;
}
