using ErpCore.Infrastructure.Import;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Application.OpeningFile;

/// <summary>
/// The columns of an opening stock file and what its cells say, before the company's stock is looked at. A header is a column's name or
/// its label in any interface language, or what other programs usually call it. What a price column of theirs means, with VAT or
/// without, its name does not say, so none is taken for the cost.
/// </summary>
internal static class OpeningFileReader
{
    public const string Warehouse = "warehouse";

    public const string Code = "code";

    /// <summary>The value of the product's characteristic; only a company that uses characteristics fills it in.</summary>
    public const string Characteristic = "characteristic";

    public const string Quantity = "quantity";

    public const string UnitCost = "unitCost";

    /// <summary>The product's name, for the person who fills the file in. It is not read.</summary>
    public const string ProductName = "name";

    /// <summary>The product's unit, for the same person. It is not read, and only a filled template has it.</summary>
    public const string Unit = "unit";

    /// <summary>The largest upload; <see cref="Limits"/> bounds what it unpacks to.</summary>
    public const int MaxBytes = 2 * 1024 * 1024;

    /// <summary>What one file may hold; the template and the refusal of a larger file name the same bounds.</summary>
    public static readonly ImportLimits Limits = new(
        Rows: StockLimits.OpeningFileLines,
        Columns: 30,
        CellLength: 1_000,
        ZipEntries: 200,
        UnpackedBytes: 5 * 1024 * 1024);

    /// <summary>The columns in the order of the template.</summary>
    public static readonly IReadOnlyList<ImportName> Columns =
    [
        Column(Warehouse, "Warehouse", "Anbar", "Склад", "Magazyn") with
        {
            Others = ["Anbar kodu", "Anbarın kodu", "Warehouse code", "Код складу", "Код склада", "Kod magazynu"],
        },
        Column(Code, "Code", "Kod", "Код", "Kod") with { Others = ImportWords.ProductCode },

        // Templates made before the column was renamed say "Characteristic", which is the column's own name, or one of the last two.
        Column(Characteristic, "Series", "Seriya", "Серія", "Seria", "Характеристика", "Cecha"),
        Column(Quantity, "Quantity", "Miqdar", "Кількість", "Ilość") with
        {
            Others = ImportWords.Quantity,
        },
        // The template of a company that pays no VAT asks for the price paid (decision 195): those names are read too.
        Column(
            UnitCost, "Unit cost (excl. VAT)", "Maya dəyəri (ƏDV-siz)", "Собівартість (без ПДВ)", "Koszt jednostkowy (bez VAT)",
            "Unit price (what you paid)", "Vahidin qiyməti (ödədiyiniz)", "Ціна за одиницю (яку ви сплатили)", "Cena jednostkowa (zapłacona)"),
        Column(ProductName, "Name", "Ad", "Назва", "Nazwa") with { Others = ImportWords.ProductName },
        Column(Unit, "Unit", "Vahid", "Одиниця", "Jednostka") with { Others = ImportWords.Unit },
    ];

    /// <summary>How many of the rows of one product a row names: a file of one row repeated would name every row in every row.</summary>
    private const int NamedDuplicates = 10;

    public static bool IsRequired(string column) => column is not (ProductName or Unit or Characteristic);

    /// <summary>
    /// The rows with their figures, or the refusal of the header, which names every wrong column. <paramref name="warehouse"/> is the
    /// code of the warehouse the whole file is about; a file with a column for it says it row by row.
    /// </summary>
    public static Result<IReadOnlyList<OpeningFileRow>> Read(ImportSheet sheet, ImportChoice? choice = null, string? warehouse = null)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        var matches = Match(sheet, choice ?? ImportChoice.None);
        var columns = Bind(matches, warehouse is not null);
        return columns.IsFailure
            ? Result.Failure<IReadOnlyList<OpeningFileRow>>(columns.Error!)
            : Result.Success<IReadOnlyList<OpeningFileRow>>([.. sheet.Rows.Select(row => Read(row, columns.Value, warehouse))]);
    }

    /// <summary>
    /// Gives every row its warehouse, product and value, and refuses the ones that cannot take stock and a product and value that are
    /// in a warehouse twice. <paramref name="products"/> also holds the products a code may mean with zeros before it.
    /// Without <paramref name="values"/> the company does not use characteristics.
    /// </summary>
    public static void Resolve(
        IReadOnlyList<OpeningFileRow> rows,
        IReadOnlyDictionary<string, OpeningWarehouse> warehouses,
        IReadOnlyDictionary<string, ProductInfo> products,
        OpeningValues? values = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(warehouses);
        ArgumentNullException.ThrowIfNull(products);
        values ??= OpeningValues.None;
        var created = new Dictionary<(Guid Product, string Key), Guid>();
        foreach (var row in rows)
        {
            if (row.WarehouseCode is { } warehouse)
            {
                row.Warehouse = warehouses.GetValueOrDefault(warehouse);
                var meant = ImportLostZeros.Meant(warehouse, padded => warehouses.GetValueOrDefault(padded) is { IsActive: true });
                if (row.Warehouse is not { IsActive: true })
                {
                    row.Errors.Add(new OpeningRowError(
                        Warehouse, null, "inventory.opening_row_warehouse", "The company has no active warehouse with this code.",
                        Typed: ImportCellRules.Typed(warehouse),
                        Meant: meant));
                }
                else if (row.IsWarehouseNumber && meant is not null)
                {
                    row.Errors.Add(TwoWays(Warehouse, warehouse, meant));
                }
            }

            if (row.ProductCode is not { } code)
            {
                continue;
            }

            row.Product = products.GetValueOrDefault(code);
            var meantProducts = ImportLostZeros.Meant(
                code, padded => products.GetValueOrDefault(padded) is { IsActive: true, Kind: not ProductKinds.Service });
            if (row.Product is not { IsActive: true } product)
            {
                row.Errors.Add(new OpeningRowError(
                    Code, null, "inventory.opening_row_product", "The company has no active product with this code.",
                    Typed: ImportCellRules.Typed(code),
                    Meant: meantProducts));
            }
            else if (row.IsProductNumber && meantProducts is not null)
            {
                row.Errors.Add(TwoWays(Code, code, meantProducts));
            }
            else if (product.Kind == ProductKinds.Service)
            {
                row.Errors.Add(new OpeningRowError(
                    Code, null, "inventory.opening_row_service", "The product is a service, and a service has no stock.",
                    Typed: ImportCellRules.Typed(code)));
            }
            else
            {
                ResolveValue(row, product.Id, values, created);
            }
        }

        // A row whose value is wrong is refused for that, and is not one of a repeated pair.
        var repeated = rows
            .Where(row => row.Warehouse is not null && row.Product is not null && !row.Errors.Any(error => error.Field == Characteristic))
            .GroupBy(row => (row.Pair, row.ValueKey))
            .Where(same => same.Count() > 1);
        foreach (var same in repeated)
        {
            int[] numbers = [.. same.Take(NamedDuplicates).Select(row => row.Number)];
            foreach (var row in same)
            {
                row.Errors.Add(new OpeningRowError(
                    null,
                    null,
                    "metadata.import_duplicate_row",
                    $"The file holds this product{(same.Key.ValueKey is null ? "" : " with this value")} in this warehouse more than once: rows {string.Join(", ", numbers)}.",
                    Rows: numbers,
                    Typed: ImportCellRules.Typed(row.ProductCode)));
            }
        }
    }

    /// <summary>
    /// The row's value. A tracked product's row with pieces names one; a row of nothing without one is about the product as a whole.
    /// A value that is new gets a made-up id, the same for every row that names it.
    /// </summary>
    private static void ResolveValue(
        OpeningFileRow row,
        Guid product,
        OpeningValues values,
        Dictionary<(Guid Product, string Key), Guid> created)
    {
        var tracked = values.InUse && values.Tracked.Contains(product);
        if (row.CharacteristicText is not { } text)
        {
            if (tracked && row.Quantity != 0 && !row.Errors.Any(error => error.Field == Characteristic))
            {
                Refuse("inventory.opening_row_characteristic_required", "This product tracks a characteristic, so the row names its value.");
            }
        }
        else if (!values.InUse)
        {
            Refuse("inventory.opening_row_characteristic_off", "The company does not use characteristics, so this cell is left empty.");
        }
        else if (!tracked)
        {
            Refuse("inventory.opening_row_characteristic_not_tracked", "This product does not track a characteristic.");
        }
        else if (values.Matches[(product, text)] is { IsFailure: true } refused)
        {
            Refuse(refused.Error!.Code, refused.Error.Message);
        }
        else
        {
            var match = values.Matches[(product, text)].Value;
            row.ValueKey = match.Key;
            row.IsNewValue = match.Id is null;
            if (match.Id is { } id)
            {
                row.CharacteristicId = id;
            }
            else
            {
                if (!created.TryGetValue((product, match.Key), out var madeUp))
                {
                    created[(product, match.Key)] = madeUp = Guid.CreateVersion7();
                }

                row.CharacteristicId = madeUp;
            }
        }

        void Refuse(string code, string message) => row.Errors.Add(new OpeningRowError(
            Characteristic, null, code, message, Typed: ImportCellRules.Typed(row.CharacteristicText)));
    }

    /// <summary>The field of every column, wrong ones included, by what was said about it and then by its header.</summary>
    public static IReadOnlyList<ImportMatch> Match(ImportSheet sheet, ImportChoice choice)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        return ImportMatch.Of(
            sheet.Header,
            ImportMatch.WidthOf(sheet),
            choice,
            cell =>
            {
                var found = cell.Text.Length == 0 ? [] : ImportName.Find(cell.Text, Columns);
                return found.Count == 1 ? (found[0], null) : (null, found.Count == 0 ? "unknown" : "ambiguous");
            },
            field => Columns.Any(column => column.Name == field) ? null : "unknown");
    }

    /// <summary>
    /// The column every cell belongs to, or a refusal that names every wrong header: a column that is guessed or dropped would load a file
    /// that says something else. A column without a header has no field; a row that has a value there is refused for it.
    /// </summary>
    private static Result<IReadOnlyList<ImportMatch>> Bind(IReadOnlyList<ImportMatch> matches, bool hasWarehouse)
    {
        List<ImportHeaderProblem> problems = [.. matches.Where(match => match.Problem is not null).Select(ImportHeaderProblem.Of)];
        problems.AddRange(Columns
            .Where(column => IsRequired(column.Name)
                && !(hasWarehouse && column.Name == Warehouse)
                && !matches.Any(match => match.Bound == column.Name))
            .Select(column => new ImportHeaderProblem(null, null, column.Name, "missing")));
        return problems.Count == 0
            ? Result.Success(matches)
            : Result.Failure<IReadOnlyList<ImportMatch>>(ImportHeaderProblem.Refusal(problems));
    }

    private static OpeningFileRow Read(ImportRow cells, IReadOnlyList<ImportMatch> columns, string? warehouse)
    {
        var row = new OpeningFileRow(cells.Number) { WarehouseCode = warehouse };
        for (var index = 0; index < Math.Max(cells.Cells.Count, columns.Count); index++)
        {
            var cell = cells[index];
            if (index < columns.Count && columns[index].IsLeftOut)
            {
                continue;
            }

            switch (index < columns.Count ? columns[index].Bound : null)
            {
                case Warehouse:
                    row.WarehouseCode = CodeOf(row, Warehouse, index, cell);
                    row.IsWarehouseNumber = cell.Kind == ImportCellKind.Number;
                    break;
                case Code:
                    row.ProductCode = CodeOf(row, Code, index, cell);
                    row.IsProductNumber = cell.Kind == ImportCellKind.Number;
                    break;
                case Characteristic when !cell.IsEmpty:
                    row.CharacteristicText = TextOf(row, Characteristic, index, cell);
                    break;
                case Quantity:
                    row.Quantity = NumberOf(row, Quantity, index, cell);
                    break;
                case UnitCost:
                    row.TypedUnitCost = ImportCellRules.Typed(cell.Text);
                    row.UnitCost = NumberOf(row, UnitCost, index, cell);
                    break;
                case null when !cell.IsEmpty:
                    row.Errors.Add(At(null, index, ImportCellRules.WithoutHeader, cell));
                    break;
            }
        }

        // Each figure fits its column by now, but their product may not.
        if (row.Errors.Count == 0 && row.TotalCost > StockLimits.Total)
        {
            row.Errors.Add(new OpeningRowError(
                UnitCost, null, "inventory.opening_row_range", "The quantity times the unit cost is too large to store.",
                Typed: row.TypedUnitCost));
        }

        return row;
    }

    private static string? CodeOf(OpeningFileRow row, string field, int index, ImportCell cell)
    {
        if (cell.IsEmpty)
        {
            row.Errors.Add(At(field, index, new Error("inventory.opening_row_required", "A row needs a warehouse code and a product code."), cell));
            return null;
        }

        // A code is only looked up, so the digits of a number will do. A new series is stored as it is written, so there they will not.
        return Taken(row, field, index, cell, ImportCellRules.CodeText(cell));
    }

    /// <summary>The text of a cell that holds one; a number is refused, because the spreadsheet may have changed it.</summary>
    private static string? TextOf(OpeningFileRow row, string field, int index, ImportCell cell) =>
        Taken(row, field, index, cell, cell.Kind == ImportCellKind.Text ? cell.Text : null);

    private static string? Taken(OpeningFileRow row, string field, int index, ImportCell cell, string? text)
    {
        var problem = ImportCellRules.Unreadable(cell) ?? (text is null ? ImportCellRules.NotText : null);
        if (problem is null)
        {
            return text;
        }

        row.Errors.Add(At(field, index, problem, cell));
        return null;
    }

    private static decimal NumberOf(OpeningFileRow row, string field, int index, ImportCell cell)
    {
        if (cell.IsEmpty)
        {
            return 0m;
        }

        Error? problem = ImportCellRules.Unreadable(cell);
        var written = 0m;
        if (problem is null
            && (cell.Kind is not (ImportCellKind.Text or ImportCellKind.Number)
                || !DecimalText.TryParse(ImportCellRules.DecimalPoint(cell.Text), out written)))
        {
            problem = new Error("inventory.opening_row_number", "The cell does not hold a number.");
        }

        if (problem is null && written < 0)
        {
            problem = new Error("inventory.opening_row_negative", "A quantity and a cost are not negative.");
        }

        // Compared before the rounding as well: a value next to the end of decimal's own range cannot be rounded safely.
        if (problem is null && !StockLimits.InRange(written))
        {
            problem = new Error("inventory.opening_row_range", "The number is too large to store.");
        }

        if (problem is not null)
        {
            row.Errors.Add(At(field, index, problem, cell));
            return 0m;
        }

        var rounded = StockCosting.Round(written, StockCosting.UnitDecimals);
        if (rounded == 0m && written != 0m && field == Quantity)
        {
            // As zero the row would count as empty and be left out without a word. A cost that rounds to zero is refused as a missing cost.
            row.Errors.Add(At(field, index, new Error("inventory.opening_row_range", "The quantity is too small to store."), cell));
            return 0m;
        }

        row.IsRounded |= rounded != written;
        return rounded;
    }

    private static OpeningRowError TwoWays(string field, string code, IReadOnlyList<string> meant)
    {
        var problem = ImportLostZeros.TwoWays(code, meant);
        return new(field, null, problem.Code, problem.Message, Typed: ImportCellRules.Typed(code), Meant: meant);
    }

    private static OpeningRowError At(string? field, int index, Error problem, ImportCell cell) =>
        new(field, index + 1, problem.Code, problem.Message, Typed: ImportCellRules.Typed(cell.Text));

    /// <summary>A column, its label in each language, and the labels it had before, which are still read.</summary>
    private static ImportName Column(string name, string en, string az, string uk, string pl, params string[] former)
    {
        var labels = new Dictionary<string, string>(StringComparer.Ordinal) { ["en"] = en, ["az"] = az, ["uk"] = uk, ["pl"] = pl };
        foreach (var (index, label) in former.Index())
        {
            labels[$"former{index}"] = label;
        }

        return new(name, labels);
    }
}

/// <summary>
/// What the file's values mean: whether the company uses characteristics, which products track one, and each text of the file read as
/// a value of its product.
/// </summary>
internal sealed record OpeningValues(
    bool InUse,
    IReadOnlySet<Guid> Tracked,
    IReadOnlyDictionary<(Guid Product, string Text), Result<CharacteristicMatch>> Matches)
{
    public static OpeningValues None { get; } =
        new(false, new HashSet<Guid>(), new Dictionary<(Guid Product, string Text), Result<CharacteristicMatch>>());
}
