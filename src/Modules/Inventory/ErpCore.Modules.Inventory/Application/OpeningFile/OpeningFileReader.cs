using ErpCore.Infrastructure.Import;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Application.OpeningFile;

/// <summary>
/// The columns of an opening stock file and what its cells say, before the company's stock is looked at. A header is a column's name or
/// its label in any interface language, or what other programs usually call it. A purchase price of theirs does not
/// say whether VAT is in it, so it is asked about and not taken for the cost.
/// </summary>
internal static class OpeningFileReader
{
    public const string Warehouse = "warehouse";

    public const string Code = "code";

    /// <summary>The value of the product's characteristic; only a company that uses characteristics fills it in.</summary>
    public const string Characteristic = "characteristic";

    public const string Quantity = "quantity";

    public const string UnitCost = "unitCost";

    /// <summary>The refusal of a product that is a service.</summary>
    public const string ServiceCode = "inventory.opening_row_service";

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
        Column(Characteristic, "Series", "Seriya", "Серія", "Seria", "Характеристика", "Cecha") with
        {
            Others = ["Партия", "Серия"],
        },
        Column(Quantity, "Quantity", "Miqdar", "Кількість", "Ilość") with
        {
            Others = ImportWords.Quantity,
        },
        // The template of a company that pays no VAT asks for the price paid (decision 195): those names are read too.
        Column(
            UnitCost, "Unit cost (excl. VAT)", "Maya dəyəri (ƏDV-siz)", "Собівартість (без ПДВ)", "Koszt jednostkowy (bez VAT)",
            "Unit price (what you paid)", "Vahidin qiyməti (ödədiyiniz)", "Ціна за одиницю (яку ви сплатили)", "Cena jednostkowa (zapłacona)") with
        {
            // The word Russian-language programs write over the cost itself (ERPCO-1107). A purchase price is still asked about.
            Others = ["Себестоимость"],
        },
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
        var columns = Bind(matches, warehouse is not null, sheet.HeaderRow);
        return columns.IsFailure
            ? Result.Failure<IReadOnlyList<OpeningFileRow>>(columns.Error!)
            : Result.Success<IReadOnlyList<OpeningFileRow>>([.. sheet.Rows.Select(row => Read(row, columns.Value, warehouse))]);
    }

    /// <summary>How many warehouses a refusal names; a company with more reads them in the list of warehouses.</summary>
    private const int NamedWarehouses = 10;

    /// <summary>Whether the cell is a column name of an opening stock file, or one that another load takes.</summary>
    public static bool IsColumn(ImportCell cell) =>
        ImportName.Find(cell.Text, Columns).Count > 0 || ImportWords.IsArticle(cell.Text) || ImportWords.Elsewhere(cell.Text).Count > 0;

    /// <summary>
    /// The matches with what a person is asked to confirm. A purchase price does not say whether VAT is in it, so it is proposed for the
    /// cost and never read as one by its name.
    /// </summary>
    public static IReadOnlyList<ImportMatch> Suggest(IReadOnlyList<ImportMatch> matches, ImportChoice choice) =>
        ImportSuggestion.Of(matches, choice, (header, readAs) =>
            readAs is not null ? null
            : ImportWords.IsArticle(header) ? Code
            : ImportWords.IsPurchasePrice(header) ? UnitCost
            : null);

    /// <summary>What was said about the file, and for the rest what the company chose for an earlier one.</summary>
    public static ImportChoice Complete(ImportMemory memory, ImportSheet sheet, ImportChoice said)
    {
        ArgumentNullException.ThrowIfNull(memory);
        return memory.Complete(sheet, said, NamedBy, Takes);
    }

    /// <summary>
    /// What of the choices is worth keeping for the next file. A warehouse column that is left out, since one warehouse was taken for
    /// every row, is left out of this file only: a later file may hold the stock of two. A caller who may not see costs changes
    /// nothing about the cost: not which column holds it, not what a purchase price is, and a column they leave out is not remembered,
    /// since it may be the cost. While series are off (<paramref name="keepsSeries"/>) a series column can only be left out, so a
    /// leave-out is kept only for a column that is known to be something else (ERPCO-1098): the rest is asked again once they are on.
    /// </summary>
    public static IReadOnlyList<ImportRemembered> New(ImportMemory memory, ImportSheet sheet, ImportChoice said, bool seesCost, bool keepsSeries)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(sheet);
        var known = Complete(memory, sheet, ImportChoice.None);
        var warehouses = HeadersOf(Warehouse);
        var costs = seesCost ? [] : HeadersOf(UnitCost);
        var other = keepsSeries
            ? []
            : sheet.Header.Index()
                .Where(column => (known.Column(column.Index) ?? NamedBy(column.Item)) is not (null or ImportChoice.NotLoaded or Characteristic))
                .Select(column => ImportRemembered.MarkOf(column.Item.Text))
                .ToHashSet(StringComparer.Ordinal);
        var purchase = sheet.Header
            .Where(cell => ImportWords.IsPurchasePrice(ImportText.Fold(cell.Text)))
            .Select(cell => ImportRemembered.MarkOf(cell.Text))
            .ToHashSet(StringComparer.Ordinal);
        return [.. memory.New(sheet, said, NamedBy, field => Takes(field) && (seesCost || field != UnitCost), keepsHidden: !seesCost)
            .Where(choice => choice.Field.Length > 0
                || ((seesCost || (choice.Value != UnitCost && !costs.Contains(choice.Mark) && !purchase.Contains(choice.Mark)))
                    && (choice.Value != ImportChoice.NotLoaded
                        || (!warehouses.Contains(choice.Mark) && (keepsSeries || other.Contains(choice.Mark))))))];

        HashSet<string> HeadersOf(string field) => sheet.Header.Index()
            .Where(column => (known.Column(column.Index) ?? NamedBy(column.Item)) == field)
            .Select(column => ImportRemembered.MarkOf(column.Item.Text))
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The sheet without its total rows: a row without a product code cannot be loaded, so one may stand anywhere.</summary>
    public static ImportSheet WithoutTotals(ImportSheet sheet, ImportChoice choice) =>
        ImportTotals.Without(sheet, Match(sheet, choice), Code, choice);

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
        OpeningWarehouse[] active = [.. warehouses.Values.Where(found => found.IsActive).OrderBy(found => found.Code, StringComparer.Ordinal)];
        var byName = active.ToLookup(found => ImportText.Fold(found.Name), StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (row.WarehouseCode is not null)
            {
                ResolveWarehouse(row, warehouses, active, byName);
            }

            // True of any product, so it does not wait for the code to be right.
            if (row.CharacteristicText is not null && !values.InUse)
            {
                RefuseValue(
                    row, "inventory.opening_row_characteristic_off", "The company does not use characteristics, so this cell is left empty.");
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
                    Code, null, ServiceCode, "The product is a service, and a service has no stock.",
                    Typed: ImportCellRules.Typed(code)));
            }
            else if (values.InUse)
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
    /// The row's warehouse, written as its code or as its name: the reports of other programs name it. A code wins over a name; a
    /// number that may have lost its zeros, and a name that two warehouses bear, say none and are refused.
    /// </summary>
    private static void ResolveWarehouse(
        OpeningFileRow row,
        IReadOnlyDictionary<string, OpeningWarehouse> warehouses,
        OpeningWarehouse[] active,
        ILookup<string, OpeningWarehouse> byName)
    {
        var written = row.WarehouseCode!;
        row.Warehouse = warehouses.GetValueOrDefault(written);
        var meant = ImportLostZeros.Meant(written, padded => warehouses.GetValueOrDefault(padded) is { IsActive: true });
        if (row.Warehouse is { IsActive: true })
        {
            if (row.IsWarehouseNumber && meant is not null)
            {
                row.Errors.Add(TwoWays(Warehouse, written, meant));
            }

            return;
        }

        OpeningWarehouse[] named = row.Warehouse is null && meant is null ? [.. byName[ImportText.Fold(written)]] : [];
        if (named.Length == 1)
        {
            // From here the row says the code, as the screen and the documents do.
            row.Warehouse = named[0];
            row.WarehouseCode = named[0].Code;
        }
        else if (named.Length > 1)
        {
            Refuse(
                "inventory.opening_row_warehouse_name",
                $"More than one warehouse has this name. Write the code instead: {string.Join(", ", Named(named))}.",
                named);
        }
        else
        {
            Refuse(
                "inventory.opening_row_warehouse",
                active.Length == 0
                    ? "The company has no active warehouse. Add one, then check the file again."
                    : $"No active warehouse has this code or name. Write one of these codes or its name: {string.Join(", ", Named(active))}.",
                active);
        }

        void Refuse(string code, string message, OpeningWarehouse[] offered) => row.Errors.Add(new OpeningRowError(
            Warehouse, null, code, message,
            Typed: ImportCellRules.Typed(written),
            Meant: meant,
            Warehouses: offered.Length == 0 ? null : Named(offered)));
    }

    /// <summary>Each warehouse as its code and name, the first of them and a mark that there are more.</summary>
    private static string[] Named(OpeningWarehouse[] warehouses) =>
    [
        .. warehouses.Take(NamedWarehouses).Select(found => $"{found.Code} ({found.Name})"),
        .. warehouses.Length > NamedWarehouses ? ["…"] : Array.Empty<string>(),
    ];

    /// <summary>
    /// The row's value, in a company that keeps them. A tracked product's row with pieces names one; a row of nothing without one is about the product as a whole.
    /// A value that is new gets a made-up id, the same for every row that names it.
    /// </summary>
    private static void ResolveValue(
        OpeningFileRow row,
        Guid product,
        OpeningValues values,
        Dictionary<(Guid Product, string Key), Guid> created)
    {
        var tracked = values.Tracked.Contains(product);
        if (row.CharacteristicText is not { } text)
        {
            // A quantity that could not be read is taken for pieces.
            var hasPieces = row.Quantity != 0 || row.Errors.Any(error => error.Field == Quantity);
            if (tracked && hasPieces && !row.Errors.Any(error => error.Field == Characteristic))
            {
                Refuse("inventory.opening_row_characteristic_required", "This product tracks a characteristic, so the row names its value.");
            }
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

        row.IsValueUnknown = tracked && row.CharacteristicId is null;

        void Refuse(string code, string message) => RefuseValue(row, code, message);
    }

    private static void RefuseValue(OpeningFileRow row, string code, string message) =>
        row.Errors.Add(new OpeningRowError(Characteristic, null, code, message, Typed: ImportCellRules.Typed(row.CharacteristicText)));

    /// <summary>The field of every column, wrong ones included, by what was said about it and then by its header.</summary>
    public static IReadOnlyList<ImportMatch> Match(ImportSheet sheet, ImportChoice choice)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        return ImportMatch.Of(
            sheet.Header,
            ImportMatch.WidthOf(sheet),
            choice,
            ByHeader,
            field => Takes(field) ? null : "unknown");
    }

    private static (string? Field, string? Problem) ByHeader(ImportCell cell)
    {
        var found = cell.Text.Length == 0 ? [] : ImportName.Find(cell.Text, Columns);
        return found.Count == 1 ? (found[0], null) : (null, found.Count == 0 ? "unknown" : "ambiguous");
    }

    private static string? NamedBy(ImportCell cell) => ByHeader(cell).Field;

    private static bool Takes(string field) => Columns.Any(column => column.Name == field);

    /// <summary>
    /// The column every cell belongs to, or a refusal that names every wrong header: a column that is guessed or dropped would load a file
    /// that says something else. A column without a header has no field; a row that has a value there is refused for it.
    /// </summary>
    private static Result<IReadOnlyList<ImportMatch>> Bind(IReadOnlyList<ImportMatch> matches, bool hasWarehouse, int headerRow)
    {
        List<ImportHeaderProblem> problems = [.. matches.Where(match => match.Problem is not null).Select(ImportHeaderProblem.Of)];
        problems.AddRange(Columns
            .Where(column => IsRequired(column.Name)
                && !(hasWarehouse && column.Name == Warehouse)
                && !matches.Any(match => match.Bound == column.Name))
            .Select(column => new ImportHeaderProblem(null, null, column.Name, "missing")));
        return problems.Count == 0
            ? Result.Success(matches)
            : Result.Failure<IReadOnlyList<ImportMatch>>(ImportHeaderProblem.Refusal(problems, headerRow));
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

        // Each figure fits its column by now, and one that was refused is 0, but their product may not fit.
        if (row.TotalCost > StockLimits.Total)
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
            row.Errors.Add(At(field, index, new Error("inventory.opening_row_required", "A row needs a warehouse, by its code or name, and a product code."), cell));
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

        // A cost is money, and "1.250" is refused rather than guessed (decision 217). Text only: a number cell of a workbook says
        // one value, whatever it looks like. The message quotes nothing, as no message about a cost does.
        if (problem is null && field == UnitCost && cell.Kind == ImportCellKind.Text
            && DecimalText.TwoReadings(cell.Text, StockCosting.UnitDecimals) is { } meant)
        {
            row.Errors.Add(At(field, index, new Error(
                "inventory.opening_row_amount_mark",
                "The cost has one point or comma and three digits after it: a thousand or a fraction, so it is not guessed. "
                + "Write it without the mark, or as a fraction with two or four decimals."), cell) with { Meant = meant });
            return 0m;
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
