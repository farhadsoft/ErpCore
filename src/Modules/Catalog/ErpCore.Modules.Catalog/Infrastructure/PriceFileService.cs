using ErpCore.Infrastructure.Export;
using ErpCore.Infrastructure.Import;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Catalog.Domain;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ErpCore.Modules.Catalog.Infrastructure;

/// <summary>
/// The price file (ERPCO-642). The load checks every row first and then asks <see cref="IPriceSettingService"/> for one draft, so it
/// writes no price table of its own and the draft follows the price screen's rules. A caller without the cost permission gets no cost
/// column, and a file that names the cost list is refused like one that names an unknown column. A file holds costs, so no cell of it
/// is logged.
/// </summary>
internal sealed partial class PriceFileService(
    CatalogDbContext db,
    ITenantContext tenant,
    IClock clock,
    ITenantProfileQuery profiles,
    ICostAccess cost,
    IPriceSettingService documents,
    ImportLock importLock,
    ImportSlot slot,
    IImportMemory memories,
    ILogger<PriceFileService> logger) : IPriceFileService
{
    /// <summary>What the import lock calls this load; one runs at a time in a company.</summary>
    private const string LockName = "prices";

    /// <summary>How many bad rows a refusal lists.</summary>
    private const int RefusedRows = 100;

    /// <summary>How many of the rows of one product a row names.</summary>
    private const int NamedDuplicates = 10;

    public async Task<PriceFileDownload> DownloadAsync(CancellationToken cancellationToken)
    {
        var today = await profiles.TodayAsync(clock, cancellationToken);
        var lists = await ListsAsync(cancellationToken);
        var listIds = lists.Select(list => new PriceListId(list.Id)).ToArray();
        // A product marked for deletion is left out: a document that names one cannot be posted.
        var products = await db.Products.AsNoTracking()
            .Where(product => !product.DeletionMarked)
            .OrderBy(product => product.Code)
            .ThenBy(product => product.Id)
            .Select(product => new { product.Id, product.Code, product.Name })
            .Take(ExportLimits.Rows)
            .ToListAsync(cancellationToken);
        // (list, product, date) is unique, so the latest date names exactly one row per list and product.
        var prices = (await db.PriceListItems.AsNoTracking()
                .Where(item => listIds.Contains(item.PriceListId) && item.ValidFrom <= today)
                .GroupBy(item => new { item.PriceListId, item.ProductId })
                .Select(items => items.OrderByDescending(item => item.ValidFrom).First())
                .ToListAsync(cancellationToken))
            .ToDictionary(item => (item.ProductId, item.PriceListId), item => item.UnitPrice);

        ExportColumn[] columns =
        [
            new(PriceFileReader.CodeColumn, ExportCellKind.Text),
            new(PriceFileReader.NameColumn, ExportCellKind.Text),
            .. lists.Select(list => new ExportColumn(list.Name, ExportCellKind.Money)),
        ];
        IReadOnlyList<ExportCell>[] rows =
        [
            .. products.Select(product => (IReadOnlyList<ExportCell>)
            [
                ExportCell.Of(product.Code),
                ExportCell.Of(product.Name),
                .. listIds.Select(list => prices.TryGetValue((product.Id, list), out var price)
                    ? ExportCell.Money(price, 4)
                    : ExportCell.Of(string.Empty)),
            ]),
        ];
        return new PriceFileDownload(today, new ExportTable("Prices", $"prices-{today:yyyy-MM-dd}", columns, rows, null));
    }

    public async Task<Result<PriceFileLoad>> LoadAsync(
        byte[] content, bool isCsv, ImportChoice choice, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<PriceFileLoad>(new Error("catalog.tenant_required", "A price document is created inside a company."));
        }

        await using var held = await importLock.TryAcquireAsync(tenantId, LockName, cancellationToken);
        if (held is null)
        {
            return Result.Failure<PriceFileLoad>(new Error(
                "metadata.import_running", "Another price file is being loaded; wait until it has finished."));
        }

        var lists = await ListsAsync(cancellationToken);
        var seesCost = await cost.CanReadAsync(cancellationToken);
        var memory = await memories.ReadAsync(ImportKinds.Prices, cancellationToken);
        var read = Opened(content, isCsv, choice, lists, memory, sheet =>
        {
            var completed = PriceFileReader.Complete(memory, sheet, choice, lists);
            var parsed = PriceFileReader.Read(sheet, lists, completed);
            return parsed.IsSuccess
                ? Result.Success((
                    File: parsed.Value with { Remembered = completed.Remembers },
                    New: PriceFileReader.New(memory, sheet, choice, lists, seesCost)))
                : Result.Failure<(PriceFile File, IReadOnlyList<ImportRemembered> New)>(parsed.Error!);
        });
        if (read.IsFailure)
        {
            return Result.Failure<PriceFileLoad>(read.Error!);
        }

        // Before the rows are judged: the corrected file is read the same way without asking again.
        await memories.SaveAsync(ImportKinds.Prices, read.Value.New, cancellationToken);
        var file = read.Value.File;
        if (file.Rows.Count == 0)
        {
            return Result.Failure<PriceFileLoad>(new Error("catalog.price_file.no_prices", "The file has no price, so nothing was loaded."));
        }

        var products = await ResolveAsync(file.Rows, cancellationToken);
        var bad = file.Rows.Where(row => row.Errors.Count > 0).ToList();
        if (bad.Count > 0)
        {
            return Result.Failure<PriceFileLoad>(new Error(
                "metadata.import_rows_invalid",
                "Some rows are not right, so nothing was loaded.",
                Extensions: new Dictionary<string, object?>
                {
                    ["counts"] = new { total = file.Rows.Count, invalid = bad.Count },
                    ["rows"] = bad.Take(RefusedRows)
                        .Select(row => new
                        {
                            row = row.Number,
                            outcome = "invalid",
                            errors = seesCost ? row.Errors : [.. row.Errors.Select(error => error.WithoutCost())],
                        })
                        .ToList(),
                }));
        }

        // Only the columns that hold a price: a download has every price type, and a document takes at most twenty.
        var priced = file.Rows.SelectMany(row => row.Prices).Select(price => price.List).ToHashSet();
        var lines = file.Rows
            .Select(row => new PriceSettingLineInput(
                products[row],
                [.. row.Prices.Select(price => new PriceSettingCellInput(price.List, PriceValue.Format(price.Price)))]))
            .ToList();
        var draft = await documents.CreateAsync(
            new PriceSettingInput(null, null, null, [.. file.Lists.Where(priced.Contains)], lines, null),
            cancellationToken);
        return draft.IsSuccess
            ? Result.Success(new PriceFileLoad(
                draft.Value.Id, lines.Count, file.Rows.Sum(row => row.Prices.Count), file.HeaderRow, file.Totals, file.Remembered))
            : Result.Failure<PriceFileLoad>(draft.Error!);
    }

    public async Task<Result<ImportLook>> LookAsync(
        byte[] content, bool isCsv, string? language, ImportChoice said, CancellationToken cancellationToken)
    {
        var lists = await ListsAsync(cancellationToken);
        var seesCost = await cost.CanReadAsync(cancellationToken);
        var memory = await memories.ReadAsync(ImportKinds.Prices, cancellationToken);
        return Opened(content, isCsv, said, lists, memory, sheet =>
        {
            var choice = PriceFileReader.Complete(memory, sheet, said, lists);
            var matches = PriceFileReader.Suggest(PriceFileReader.Match(sheet, lists, choice), lists, choice);
            return Result.Success(ImportLook.Of(
                ImportTotals.Without(sheet, ImportSuggestion.Agreed(matches), PriceFileReader.CodeColumn, choice),
                matches,
                [
                    new ImportLookField(PriceFileReader.CodeColumn, PriceFileReader.Label(PriceFileReader.CodeColumn, language), Needed: true),
                    new ImportLookField(PriceFileReader.NameColumn, PriceFileReader.Label(PriceFileReader.NameColumn, language), Needed: false),
                    .. lists.Select(list => new ImportLookField(PriceFileReader.FieldOf(list), list.Name, Needed: false)),
                ],
                // A column nothing names may hold costs, the cost list's own column above all, which is not named to this caller either.
                field => seesCost || field is not null) with
            {
                Remembered = choice.Remembers,
            });
        });
    }

    /// <summary>The price types the caller may see, in the order of the download's columns.</summary>
    private async Task<List<PriceFileList>> ListsAsync(CancellationToken cancellationToken)
    {
        var visible = await cost.CanReadAsync(cancellationToken) ? db.PriceLists : db.PriceLists.WithoutCost();
        return await visible.AsNoTracking()
            .OrderByDescending(list => list.IsDefault)
            .ThenBy(list => list.Name)
            .ThenBy(list => list.Id)
            .Select(list => new PriceFileList(list.Id.Value, list.Name, list.StandardKind))
            .ToListAsync(cancellationToken);
    }

    /// <summary>Reads the file in the one slot every import shares.</summary>
    private Result<T> Opened<T>(
        byte[] content,
        bool isCsv,
        ImportChoice choice,
        IReadOnlyList<PriceFileList> lists,
        ImportMemory memory,
        Func<ImportSheet, Result<T>> read)
    {
        if (!slot.TryTake())
        {
            return Result.Failure<T>(new Error(
                "metadata.import_busy", "The server is reading another file; try again in a moment."));
        }

        try
        {
            var sheet = ImportFileReader.ReadTable(
                content, isCsv, PriceFileReader.Limits, choice, cell => PriceFileReader.IsColumn(cell, lists) || memory.KnowsColumn(cell));
            return sheet.IsSuccess ? read(sheet.Value) : Result.Failure<T>(ForCaller(sheet.Error!));
        }
        finally
        {
            slot.Release();
        }
    }

    /// <summary>The product of every row, by its code; a row whose code names no product to price, or names one twice, is refused.</summary>
    private async Task<Dictionary<PriceFileRow, Guid>> ResolveAsync(IReadOnlyList<PriceFileRow> rows, CancellationToken cancellationToken)
    {
        // A code a spreadsheet could take for a formula comes back with the apostrophe the download put before it.
        var codes = rows.Select(row => row.Code).OfType<string>().ToList();
        var asked = codes.Concat(codes.Where(code => code.StartsWith('\'')).Select(code => code[1..])).Distinct().ToArray();
        var found = await db.Products.AsNoTracking()
            .Where(product => asked.Contains(product.Code))
            .Select(product => new { product.Id, product.Code, product.DeletionMarked })
            .ToListAsync(cancellationToken);
        var exact = found.ToDictionary(product => product.Code, StringComparer.Ordinal);
        var guarded = found
            .Where(product => CellSanitizer.Text(product.Code) != product.Code)
            .ToDictionary(product => CellSanitizer.Text(product.Code), StringComparer.Ordinal);

        string[] padded = 
        [
            .. rows.Where(row => row.Code is { } code && (row.IsCodeNumber || !exact.ContainsKey(code)))
                .SelectMany(row => ImportLostZeros.Candidates(row.Code!)).Distinct(),
        ];
        var zeroed = padded.Length == 0
            ? []
            : await db.Products.AsNoTracking()
                .Where(product => padded.Contains(product.Code) && !product.DeletionMarked)
                .Select(product => product.Code)
                .ToHashSetAsync(StringComparer.Ordinal, cancellationToken);

        var products = new Dictionary<PriceFileRow, Guid>();
        foreach (var row in rows)
        {
            if (row.Code is not { } code)
            {
                continue;
            }

            if (!exact.TryGetValue(code, out var product) && !guarded.TryGetValue(code, out product))
            {
                row.Errors.Add(new PriceFileRowError(
                    null, "catalog.price_file.product_unknown", "The company has no product with this code.",
                    Typed: ImportCellRules.Typed(code),
                    Meant: ImportLostZeros.Meant(code, zeroed.Contains)));
            }
            else if (product.DeletionMarked)
            {
                row.Errors.Add(new PriceFileRowError(
                    null, "catalog.price_file.product_marked", "The product is marked for deletion.",
                    Typed: ImportCellRules.Typed(code)));
            }
            else if (row.IsCodeNumber && ImportLostZeros.Meant(code, zeroed.Contains) is { } meant)
            {
                var twoWays = ImportLostZeros.TwoWays(code, meant);
                row.Errors.Add(new PriceFileRowError(
                    null, twoWays.Code, twoWays.Message, Typed: ImportCellRules.Typed(code), Meant: meant));
            }
            else
            {
                products[row] = product.Id.Value;
            }
        }

        foreach (var same in products.GroupBy(pair => pair.Value, pair => pair.Key).Where(same => same.Count() > 1))
        {
            int[] numbers = [.. same.Take(NamedDuplicates).Select(row => row.Number)];
            foreach (var row in same)
            {
                row.Errors.Add(new PriceFileRowError(
                    null,
                    "metadata.import_duplicate_row",
                    $"The file holds this product more than once: rows {string.Join(", ", numbers)}.",
                    numbers,
                    Typed: ImportCellRules.Typed(row.Code)));
            }
        }

        return products;
    }

    /// <summary>An unreadable file's exception type goes to the log; the caller gets the advice only.</summary>
    private Error ForCaller(Error error)
    {
        if (error.Extensions?.GetValueOrDefault(ImportFileReader.CauseKey) is not string cause)
        {
            return error;
        }

        Log.Unreadable(logger, cause);
        return error with { Extensions = null };
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "An uploaded price file could not be read: {ExceptionType}")]
        public static partial void Unreadable(ILogger logger, string exceptionType);
    }
}
