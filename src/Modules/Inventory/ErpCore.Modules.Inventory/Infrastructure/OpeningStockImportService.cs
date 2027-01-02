using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Import;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Application.OpeningFile;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Npgsql;
using Wolverine.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// Loads opening stock from a file. All of it goes in with one transaction or none does: half a load looks like a full one. The file is
/// read and checked again on an apply, and the rows are decided under the locks of their balances (see
/// <see cref="StockPostingService.LockOpeningAsync"/>), so a load cannot act on stock that changes meanwhile.
///
/// A file holds costs and codes, and a parser's or the database's message can quote them: a failure is logged as the type of the
/// exception, never the exception itself.
/// </summary>
internal sealed partial class OpeningStockImportService(
    InventoryDbContext db,
    StockPostingService stock,
    IProductQuery products,
    IProductCharacteristics characteristics,
    ITenantProfileQuery profiles,
    IClosingDateLock closingDate,
    IOpeningStockReadiness ledger,
    IClock clock,
    IVatStatusQuery vatStatus,
    IEmployeeDirectory employees,
    ICostAccess costs,
    IDbContextOutbox<InventoryDbContext> outbox,
    IIdempotencyRecorder idempotency,
    ImportLock importLock,
    ImportSlot slot,
    IImportMemory memories,
    ILogger<OpeningStockImportService> logger) : IOpeningStockImport
{
    /// <summary>What the import lock calls this load; one runs at a time in a company.</summary>
    private const string LockName = "opening-stock";

    /// <summary>How many bad rows the refusal of a load lists; the preview lists them all.</summary>
    private const int RefusedRows = 100;

    public Task<bool> UsesCharacteristicsAsync(CancellationToken cancellationToken) =>
        db.Settings.AnyAsync(settings => settings.UseCharacteristics, cancellationToken);

    public Task<Result<OpeningFilePreview>> PreviewAsync(
        byte[] content, bool isCsv, DateOnly? asOf, OpeningFileChoice choice, CancellationToken cancellationToken) =>
        GuardedAsync(
            async () =>
            {
                var read = await ReadAsync(content, isCsv, asOf, choice, cancellationToken);
                if (read.IsFailure)
                {
                    return Result.Failure<OpeningFilePreview>(read.Error!);
                }

                var file = read.Value;
                await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
                {
                    var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);
                    if (ClosedPeriod.Refusal(file.AsOf, closing, "/asOf") is { } closed)
                    {
                        return Result.Failure<OpeningFilePreview>(closed);
                    }
                }

                var unnamed = await stock.UnnamedAsync(file.Rows, file.AsOf, cancellationToken);
                return Result.Success(new OpeningFilePreview(
                    file.AsOf, file.Currency, await CheckAsync(file, cancellationToken), unnamed.First, unnamed.Count, file.HeaderRow, file.Totals, file.Remembered));
            },
            cancellationToken);

    public async Task<Result<ImportLook>> LookAsync(
        byte[] content, bool isCsv, string? language, ImportChoice said, CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } company)
        {
            return Result.Failure<ImportLook>(new Error("inventory.tenant_required", "Stock is posted inside a company."));
        }

        var characteristicsInUse = await UsesCharacteristicsAsync(cancellationToken);
        var vatPayer = await vatStatus.IsPayerOnAsync(CompanyTime.Today(clock.UtcNow, company.TimeZone), cancellationToken);
        var seesCost = await costs.CanReadAsync(cancellationToken);
        var memory = await memories.ReadAsync(ImportKinds.OpeningStock, cancellationToken);
        return Opened(content, isCsv, said, memory, sheet =>
        {
            var choice = OpeningFileReader.Complete(memory, sheet, said);
            var matches = OpeningFileReader.Suggest(OpeningFileReader.Match(sheet, choice), choice);
            return Result.Success(ImportLook.Of(
                ImportTotals.Without(sheet, ImportSuggestion.Agreed(matches), OpeningFileReader.Code, choice),
                matches,
                OpeningStockTemplate.Fields(language, characteristicsInUse, vatPayer),
                field => seesCost || field is not (null or OpeningFileReader.UnitCost)) with
            {
                Remembered = choice.Remembers,
            });
        });
    }

    public async Task<Result<OpeningFileLoad>> ApplyAsync(
        byte[] content,
        bool isCsv,
        DateOnly? asOf,
        Guid? employeeId,
        OpeningFileChoice choice,
        CancellationToken cancellationToken)
    {
        var company = await stock.CompanyAsync(cancellationToken);
        if (company.IsFailure)
        {
            return Result.Failure<OpeningFileLoad>(company.Error!);
        }

        return await GuardedAsync(
            async () =>
            {
                await using var held = await importLock.TryAcquireAsync(company.Value.Tenant, LockName, cancellationToken);
                if (held is null)
                {
                    return Result.Failure<OpeningFileLoad>(new Error(
                        "metadata.import_running", "Another opening stock file is being loaded; wait until it has finished."));
                }

                var read = await ReadAsync(content, isCsv, asOf, choice, cancellationToken);
                if (read.IsFailure)
                {
                    return Result.Failure<OpeningFileLoad>(read.Error!);
                }

                // Asked before the transaction: a refusal of the rows leaves out what may be a cost.
                var seesCost = await costs.CanReadAsync(cancellationToken);

                // A row that is wrong by itself refuses the file already, so nothing has to be locked to say so.
                if (read.Value.Rows.Any(row => row.Errors.Count > 0))
                {
                    return Refused(await CheckAsync(read.Value, cancellationToken), seesCost);
                }

                // A value is saved on Catalog's connection, so the new ones are made before the transaction, and only once the whole
                // file is right.
                var checkedRows = await CheckAsync(read.Value, cancellationToken);
                if (checkedRows.Any(row => row.Outcome == OpeningOutcomes.Invalid))
                {
                    return Refused(checkedRows, seesCost);
                }

                if (await CreateValuesAsync(checkedRows, cancellationToken) is { } problem)
                {
                    return Result.Failure<OpeningFileLoad>(problem);
                }

                // The employee is settled before the transaction: the own record is saved on Identity's connection.
                var employee = await EmployeeStamp.ResolveAsync(employees, employeeId, cancellationToken);
                return employee.IsFailure
                    ? Result.Failure<OpeningFileLoad>(employee.Error!)
                    : await PostAsync(read.Value, company.Value, employee.Value, seesCost, cancellationToken);
            },
            cancellationToken);
    }

    private async Task<Result<OpeningFileLoad>> PostAsync(
        OpeningFile file,
        (TenantId Tenant, Currency Currency, string TimeZone) company,
        EmployeeSummary employee,
        bool seesCost,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            // The company row first: a closing waits for this load, or this load sees its date.
            var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);
            if (ClosedPeriod.Refusal(file.AsOf, closing, "/asOf") is { } closed)
            {
                return Result.Failure<OpeningFileLoad>(closed);
            }

            // Before the balances, as every posting takes it. The file was read before it, so what its series rest on is asked again.
            await CharacteristicPostingLock.HoldForPostingAsync(db, company.Tenant, cancellationToken);
            if (!await SeriesStillKeptAsync(file.Rows, cancellationToken))
            {
                return Result.Failure<OpeningFileLoad>(new Error(
                    "metadata.import_stopped", "Characteristics were changed while the file was being loaded. Load the same file again."));
            }

            var balances = await stock.LockOpeningAsync(file.Rows, company.Tenant, cancellationToken);

            // After the locks, so a posting or a cancel that was in flight has committed and is seen.
            var rows = await CheckAsync(file, cancellationToken);
            if (rows.Any(row => row.Outcome == OpeningOutcomes.Invalid))
            {
                db.ChangeTracker.Clear();
                return Refused(rows, seesCost);
            }

            // A row that became one to add only now has no value made for it: stock changed while the file was being loaded.
            if (rows.Any(row => row.CreatesCharacteristic))
            {
                db.ChangeTracker.Clear();
                return Result.Failure<OpeningFileLoad>(new Error(
                    "metadata.import_stopped", "Stock changed while the file was being loaded. Load the same file again."));
            }

            var posted = await stock.PostOpeningFileAsync(
                [.. rows.Where(row => row.Outcome == OpeningOutcomes.New)],
                balances,
                new OpeningFilePosting(
                    company.Tenant, company.Currency, company.TimeZone, file.AsOf, clock.UtcNow, employee.Id, employee.Name),
                cancellationToken);
            if (posted.IsFailure)
            {
                db.ChangeTracker.Clear();
                return Result.Failure<OpeningFileLoad>(posted.Error!);
            }

            foreach (var stockMoved in posted.Value.Events)
            {
                await outbox.PublishAsync(stockMoved);
            }

            var load = new OpeningFileLoad(file.AsOf, company.Currency, OpeningFileCounts.Of(rows), posted.Value.Documents);
            await idempotency.RecordAsync(db, load);

            // The flush saves the documents and the key and commits this transaction.
            await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
            return Result.Success(load);
        }
        catch
        {
            // GH #38: a fault rolls the transaction back, so nothing this attempt tracked may stay on the scope.
            db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>
    /// Whether the switch, the marks and the values the rows name are as the file was read. A value still to be made is left to the
    /// check after the balances are locked.
    /// </summary>
    private async Task<bool> SeriesStillKeptAsync(IReadOnlyList<OpeningFileRow> rows, CancellationToken cancellationToken)
    {
        var named = rows.Where(row => row.CharacteristicId is not null).ToList();
        if (named.Count == 0)
        {
            return true;
        }

        if (!await UsesCharacteristicsAsync(cancellationToken))
        {
            return false;
        }

        var products = named.Select(row => row.Product!.Id).Distinct().ToList();
        if ((await characteristics.TrackedAsync(products, cancellationToken)).Count < products.Count)
        {
            return false;
        }

        var ids = named.Where(row => !row.IsNewValue).Select(row => row.CharacteristicId!.Value).Distinct().ToList();
        var values = await characteristics.GetAsync(ids, cancellationToken);
        return ids.All(id => values.TryGetValue(id, out var value) && value.IsActive);
    }

    /// <summary>The values of the rows that will be added and that their products do not have yet.</summary>
    private async Task<Error?> CreateValuesAsync(IReadOnlyList<OpeningCheckedRow> rows, CancellationToken cancellationToken)
    {
        foreach (var row in rows.Where(row => row.CreatesCharacteristic).Select(row => row.Row))
        {
            var created = await characteristics.FindOrCreateAsync(row.Product!.Id, row.CharacteristicText, cancellationToken);
            if (created.IsFailure)
            {
                return created.Error;
            }

            row.CharacteristicId = created.Value;
            row.IsNewValue = false;
        }

        return null;
    }

    /// <summary>The file's rows with their warehouses, products and values, once the company can enter opening stock on that date.</summary>
    private async Task<Result<OpeningFile>> ReadAsync(
        byte[] content, bool isCsv, DateOnly? asOf, OpeningFileChoice choice, CancellationToken cancellationToken)
    {
        var date = await OpeningStockRules.CheckAsync(asOf, profiles, ledger, clock, cancellationToken);
        if (date.IsFailure)
        {
            return Result.Failure<OpeningFile>(date.Error!);
        }

        string? warehouse = null;
        if (choice.WarehouseId is { } id)
        {
            warehouse = await db.Warehouses.AsNoTracking()
                .Where(found => found.Id == new WarehouseId(id) && found.IsActive)
                .Select(found => found.Code)
                .FirstOrDefaultAsync(cancellationToken);
            if (warehouse is null)
            {
                return Result.Failure<OpeningFile>(new Error("inventory.warehouse_not_found", "The company has no active warehouse with this id."));
            }
        }

        var seesCost = await costs.CanReadAsync(cancellationToken);
        var keepsSeries = await UsesCharacteristicsAsync(cancellationToken);
        var memory = await memories.ReadAsync(ImportKinds.OpeningStock, cancellationToken);
        var read = Opened(content, isCsv, choice.Columns, memory, sheet =>
        {
            var columns = OpeningFileReader.Complete(memory, sheet, choice.Columns);
            var table = OpeningFileReader.WithoutTotals(sheet, columns);
            var rows = OpeningFileReader.Read(table, columns, warehouse);
            return rows.IsSuccess
                ? Result.Success(new ReadTable(
                    rows.Value,
                    table.HeaderRow,
                    table.LeftOut,
                    columns.Remembers,
                    OpeningFileReader.New(memory, sheet, choice.Columns, seesCost, keepsSeries)))
                : Result.Failure<ReadTable>(rows.Error!);
        });
        if (read.IsFailure)
        {
            return Result.Failure<OpeningFile>(read.Error!);
        }

        var (rows, headerRow, totals, remembered, chosen) = read.Value;

        // Before the rows are judged: the corrected file is read the same way without asking again.
        await memories.SaveAsync(ImportKinds.OpeningStock, chosen, cancellationToken);

        string[] productCodes = [.. rows.Select(row => row.ProductCode).OfType<string>().Distinct(StringComparer.Ordinal)];
        // All of them: a row may name its warehouse by the name, and a refusal names the codes there are.
        var warehouses = await db.Warehouses.AsNoTracking()
            .Select(warehouse => new OpeningWarehouse(warehouse.Id.Value, warehouse.Code, warehouse.Name, warehouse.IsActive))
            .ToListAsync(cancellationToken);
        var known = await products.GetByCodesAsync(productCodes, cancellationToken);
        string[] padded = 
        [
            .. rows.Where(row => row.ProductCode is { } code && (row.IsProductNumber || !known.ContainsKey(code)))
                .SelectMany(row => ImportLostZeros.Candidates(row.ProductCode!)).Distinct(StringComparer.Ordinal),
        ];
        var named = padded.Length == 0
            ? known
            : known.Concat((await products.GetByCodesAsync(padded, cancellationToken)).Where(product => !known.ContainsKey(product.Key)))
                .ToDictionary(StringComparer.Ordinal);
        OpeningFileReader.Resolve(
            rows,
            warehouses.ToDictionary(warehouse => warehouse.Code, StringComparer.Ordinal),
            named,
            await ValuesAsync(rows, known, cancellationToken));

        // The rules above found the company, so it has a profile.
        var profile = await profiles.GetCurrentAsync(cancellationToken)
            ?? throw new InvalidOperationException("The company of the request has no profile.");
        return Result.Success(new OpeningFile(date.Value, profile.BaseCurrency, rows, headerRow, totals, remembered));
    }

    /// <summary>What the file's values mean, read without creating anything.</summary>
    private async Task<OpeningValues> ValuesAsync(
        IReadOnlyList<OpeningFileRow> rows,
        IReadOnlyDictionary<string, ProductInfo> known,
        CancellationToken cancellationToken)
    {
        if (!await UsesCharacteristicsAsync(cancellationToken))
        {
            return OpeningValues.None;
        }

        var tracked = await characteristics.TrackedAsync(known.Values.Select(product => product.Id).ToList(), cancellationToken);
        var asked = rows
            .Where(row => row.CharacteristicText is not null && row.ProductCode is not null && known.ContainsKey(row.ProductCode))
            .Select(row => (Product: known[row.ProductCode!].Id, Text: row.CharacteristicText!))
            .Where(question => tracked.Contains(question.Product))
            .Distinct()
            .ToList();
        var matches = await characteristics.MatchAsync(
            [.. asked.Select(question => (question.Product, (string?)question.Text))], cancellationToken);
        return new OpeningValues(
            InUse: true, tracked, asked.Zip(matches).ToDictionary(pair => pair.First, pair => pair.Second));
    }

    /// <summary>Reads the file in the one slot every import shares, and gives the slot back before anything is posted.</summary>
    private Result<T> Opened<T>(
        byte[] content, bool isCsv, ImportChoice choice, ImportMemory memory, Func<ImportSheet, Result<T>> read)
    {
        if (!slot.TryTake())
        {
            return Result.Failure<T>(new Error(
                "metadata.import_busy", "The server is reading another file; try again in a moment."));
        }

        try
        {
            var sheet = ImportFileReader.ReadTable(
                content, isCsv, OpeningFileReader.Limits, choice, cell => OpeningFileReader.IsColumn(cell) || memory.KnowsColumn(cell));
            return sheet.IsSuccess ? read(sheet.Value) : Result.Failure<T>(ForCaller(sheet.Error!));
        }
        finally
        {
            slot.Release();
        }
    }

    private async Task<IReadOnlyList<OpeningCheckedRow>> CheckAsync(OpeningFile file, CancellationToken cancellationToken) =>
        OpeningFileCheck.Run(
            file.Rows,
            await stock.OpeningStateAsync([.. file.Rows.Where(row => row.IsPlaced)], file.AsOf, cancellationToken));

    private static Result<OpeningFileLoad> Refused(IReadOnlyList<OpeningCheckedRow> rows, bool seesCost) =>
        Result.Failure<OpeningFileLoad>(new Error(
            "metadata.import_rows_invalid",
            "Some rows are not right, so nothing was loaded.",
            Extensions: new Dictionary<string, object?>
            {
                ["counts"] = OpeningFileCounts.Of(rows),
                ["rows"] = rows
                    .Where(row => row.Outcome == OpeningOutcomes.Invalid)
                    .Take(RefusedRows)
                    .Select(row => new
                    {
                        row = row.Row.Number,
                        outcome = row.Outcome,
                        errors = seesCost ? row.Errors : [.. row.Errors.Select(error => error.WithoutCost())],
                    })
                    .ToList(),
            }));

    /// <summary>
    /// Runs a check or a load and answers a fault without its message. A unique violation goes on: it is how a repeat of the key that lost
    /// the race shows, and the idempotency filter answers it.
    /// </summary>
    private async Task<Result<T>> GuardedAsync<T>(Func<Task<Result<T>>> run, CancellationToken cancellationToken)
    {
        try
        {
            return await run();
        }
        catch (Exception exception) when (
            !(exception is OperationCanceledException && cancellationToken.IsCancellationRequested) && !IsUniqueViolation(exception))
        {
            Log.Stopped(logger, exception.GetType().Name);
            return Result.Failure<T>(new Error(
                "metadata.import_stopped",
                "The load stopped because of a server error. Load the same file again: what was saved is not added twice."));
        }
    }

    private static bool IsUniqueViolation(Exception? exception) =>
        exception is not null
        && (exception is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } || IsUniqueViolation(exception.InnerException));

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

    /// <summary>The rows of a file as they are read, and what of the person's choices is new.</summary>
    private sealed record ReadTable(
        IReadOnlyList<OpeningFileRow> Rows,
        int HeaderRow,
        IReadOnlyList<ImportTotalRow> Totals,
        bool Remembered,
        IReadOnlyList<ImportRemembered> Chosen);

    private sealed record OpeningFile(
        DateOnly AsOf,
        Currency Currency,
        IReadOnlyList<OpeningFileRow> Rows,
        int HeaderRow,
        IReadOnlyList<ImportTotalRow> Totals,
        bool Remembered);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "An uploaded opening stock file could not be read: {ExceptionType}")]
        public static partial void Unreadable(ILogger logger, string exceptionType);

        [LoggerMessage(Level = LogLevel.Error, Message = "An opening stock file stopped: {ExceptionType}")]
        public static partial void Stopped(ILogger logger, string exceptionType);
    }
}
