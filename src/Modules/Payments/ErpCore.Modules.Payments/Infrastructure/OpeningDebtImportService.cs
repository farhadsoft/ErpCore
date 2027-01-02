using System.Globalization;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Export;
using ErpCore.Infrastructure.Import;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Application.DebtFile;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// Loads old debts from a file. It only reads and checks: the debts are written by the same saving a person's typing goes through, all in
/// its one transaction, and that saving asks the rules again under its locks.
///
/// A file holds names and debts, and a parser's or the database's message can quote them: a failure is logged as the type of the
/// exception, never the exception itself.
/// </summary>
internal sealed partial class OpeningDebtImportService(
    PaymentsDbContext db,
    IOpeningDebtService customerDebts,
    ISupplierOpeningDebtService supplierDebts,
    IPartyQuery parties,
    ITenantProfileQuery profiles,
    ITenantAccessResolver access,
    TenantContext tenant,
    ImportLock importLock,
    ImportSlot slot,
    IImportMemory memories,
    ILogger<OpeningDebtImportService> logger) : IOpeningDebtImport
{
    /// <summary>How many bad rows the refusal of a load lists; the check lists them all.</summary>
    private const int RefusedRows = 100;

    private static readonly Error NothingToSave = new(
        "payments.opening_file_empty", "No row of the file has a debt, so there is nothing to load.");

    private static readonly Error BooksChanged = new(
        "payments.opening_file_books_changed",
        "The books changed while the file was being loaded, so no debt was written. Load the same file again.");

    public async Task<Result<ExportFile>> TemplateAsync(PartyRole role, string? language, CancellationToken cancellationToken) =>
        await profiles.GetCurrentAsync(cancellationToken) is { } company
            ? Result.Success(DebtFileTemplate.Write(role, company.BaseCurrency, company.CountryCode, language))
            : Result.Failure<ExportFile>(PaymentsService.TenantRequired);

    public Task<Result<DebtFilePreview>> PreviewAsync(
        PartyRole role, byte[] content, bool isCsv, ImportChoice choice, CancellationToken cancellationToken) =>
        GuardedAsync(
            () => CheckAsync(role, () => ParseAsync(role, content, isCsv, choice, cancellationToken), cancellationToken), cancellationToken);

    public async Task<Result<ImportLook>> LookAsync(
        PartyRole role, byte[] content, bool isCsv, string? language, ImportChoice said, CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is null)
        {
            return Result.Failure<ImportLook>(PaymentsService.TenantRequired);
        }

        var memory = await memories.ReadAsync(KindOf(role), cancellationToken);
        return Opened(role, content, isCsv, said, memory, sheet =>
        {
            var choice = DebtFileReader.Complete(memory, sheet, said, role);
            var matches = DebtFileReader.Match(sheet, choice, role);
            return Result.Success(ImportLook.Of(
                DebtFileReader.WithoutTotals(sheet, matches, choice, role),
                DebtFileReader.Shown(matches, role),
                DebtFileTemplate.Fields(role, language),
                _ => true) with
            {
                Remembered = choice.Remembers,
            });
        });
    }

    public async Task<Result<DebtFileLoad>> ApplyAsync(
        PartyRole role, byte[] content, bool isCsv, ImportChoice choice, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } company)
        {
            return Result.Failure<DebtFileLoad>(PaymentsService.TenantRequired);
        }

        return await GuardedAsync(
            async () =>
            {
                await using var held = await importLock.TryAcquireAsync(
                    company, role == PartyRole.Customer ? "opening-debts" : "supplier-opening-debts", cancellationToken);
                if (held is null)
                {
                    return Result.Failure<DebtFileLoad>(new Error(
                        "metadata.import_running", "Another file of old debts is being loaded; wait until it has finished."));
                }

                // Read once: a second check takes these rows again and does not ask for the reading slot, which another file may hold by
                // then.
                Result<(IReadOnlyList<DebtFileRow> Rows, DebtFileTable Table)>? kept = null;
                async Task<Result<(IReadOnlyList<DebtFileRow> Rows, DebtFileTable Table)>> RowsAsync() =>
                    kept ??= await ParseAsync(role, content, isCsv, choice, cancellationToken);

                var read = await CheckAsync(role, RowsAsync, cancellationToken);
                if (read.IsFailure)
                {
                    return Result.Failure<DebtFileLoad>(read.Error!);
                }

                var file = read.Value;
                if (file.Totals.Invalid > 0)
                {
                    return Result.Failure<DebtFileLoad>(Refused(file));
                }

                if (file.Totals.ToSave == 0)
                {
                    return Result.Failure<DebtFileLoad>(NothingToSave);
                }

                var saved = await SaveAsync(role, file, cancellationToken);
                if (saved.IsSuccess || saved.Error!.Extensions?.ContainsKey("line") != true)
                {
                    return saved;
                }

                // A line that was right a moment ago is not now: somebody wrote a debt or changed a customer meanwhile. Asked again, the
                // file names its own rows.
                var again = await CheckAsync(role, RowsAsync, cancellationToken);
                return Result.Failure<DebtFileLoad>(
                    again.IsFailure ? again.Error!
                    : again.Value.Totals.Invalid > 0 ? Refused(again.Value)
                    : BooksChanged);
            },
            cancellationToken);
    }

    private async Task<Result<DebtFileLoad>> SaveAsync(PartyRole role, DebtFilePreview file, CancellationToken cancellationToken)
    {
        var load = new DebtFileLoad(file.EntryDate, file.Currency, file.Totals);
        var debts = file.Rows.Where(row => row.Outcome == DebtOutcomes.New);
        return role == PartyRole.Customer
            ? await customerDebts.RecordFileAsync(
                [
                    .. debts.Select(row => new OpeningDebtLine(
                        row.PartyId!.Value, row.DebtNumber, Text(row.DocumentDate), row.Amount, Text(row.DueDate))),
                ],
                _ => load,
                cancellationToken)
            : await supplierDebts.RecordFileAsync(
                [
                    .. debts.GroupBy(row => row.PartyId!.Value)
                        .Select(own => new SupplierOpeningDebtLine(own.Key, own.Sum(row => row.Amount))),
                ],
                _ => load,
                cancellationToken);
    }

    /// <summary>The file's rows with their customers or suppliers, once the company can write such debts.</summary>
    private async Task<Result<DebtFilePreview>> CheckAsync(
        PartyRole role,
        Func<Task<Result<(IReadOnlyList<DebtFileRow> Rows, DebtFileTable Table)>>> file,
        CancellationToken cancellationToken)
    {
        var customer = role == PartyRole.Customer;
        var allowed = customer ? await customerDebts.TermsAsync(cancellationToken) : await supplierDebts.TermsAsync(cancellationToken);
        if (allowed.IsFailure)
        {
            return Result.Failure<DebtFilePreview>(allowed.Error!);
        }

        var read = await file();
        if (read.IsFailure)
        {
            return Result.Failure<DebtFilePreview>(read.Error!);
        }

        var terms = allowed.Value;
        var (parsed, table) = read.Value;
        // A check writes on its rows, so each takes its own.
        DebtFileRow[] rows = [.. parsed.Select(row => row.Copy())];
        var owing = DebtFileCheck.Owing(rows);
        var matches = await MatchAsync(role, owing, terms.Country, cancellationToken);
        await NameSameAsync(role, owing, matches, await HasAsync(PartiesPermissions.Read), cancellationToken);
        DebtFileCheck.Resolve(owing, matches, role);
        Guid[] named = [.. owing.Select(row => row.PartyId).OfType<Guid>().Distinct()];
        if (customer)
        {
            DebtFileCheck.Date(owing, terms);
            DebtFileCheck.AgainstBooks(
                owing, await customerDebts.StandingAsync(named, cancellationToken), await HasAsync(PaymentsPermissions.Read));
        }
        else
        {
            // The rights the list of these debts asks for.
            DebtFileCheck.AgainstBooks(
                owing,
                await supplierDebts.StandingAsync(named, cancellationToken),
                await HasAsync(PaymentsPermissions.Out) && await HasAsync(InventoryPermissions.CostRead));
        }

        return Result.Success(new DebtFilePreview(
            terms.Start,
            terms.Currency.Code,
            customer ? OldDebtNumbers.TotalIn(terms.Country) : null,
            customer ? terms.Start.AddDays(-1) : null,
            DebtFileTotals.Of(rows),
            rows,
            table));

        Task<bool> HasAsync(string permission) => AuthorizationSetup.HasPermissionAsync(access, tenant, permission, cancellationToken);
    }

    /// <summary>Whom the rows mean. A tax ID that was a number and that nobody has is looked for once more with the zeros it may have lost.</summary>
    private async Task<IReadOnlyList<PartyMatch>> MatchAsync(
        PartyRole role, List<DebtFileRow> rows, string country, CancellationToken cancellationToken)
    {
        PartyMatch[] matches =
        [
            .. await parties.MatchAsync(role, [.. rows.Select(row => new PartyDescription(row.TaxId, row.Name))], cancellationToken),
        ];
        var lost = rows.Index()
            .Where(row => row.Item.IsTaxIdNumber && matches[row.Index].Found.Count == 0)
            .SelectMany(row => DebtFileReader.WithLostZeros(row.Item.TaxId!, country).Select(taxId => (row.Index, TaxId: taxId)))
            .ToList();
        if (lost.Count == 0)
        {
            return matches;
        }

        var again = await parties.MatchAsync(role, [.. lost.Select(row => new PartyDescription(row.TaxId, null))], cancellationToken);
        foreach (var same in lost.Zip(again).GroupBy(row => row.First.Index))
        {
            // Two lengths can find two parties; both are answered, and the row is refused.
            PartySummary[] found = [.. same.SelectMany(row => row.Second.Found)];
            if (found.Length > 0)
            {
                matches[same.Key] = new PartyMatch(found);
                string[] taxIds = [.. same.Where(row => row.Second.Found.Count > 0).Select(row => row.First.TaxId)];
                rows[same.Key].MeantTaxIds = taxIds.Length > 1 ? taxIds : null;
            }
        }

        return matches;
    }

    /// <summary>For a row whose tax ID nobody has: who has exactly its name, so a mistyped tax ID shows beside the right one.</summary>
    private async Task NameSameAsync(
        PartyRole role, List<DebtFileRow> rows, IReadOnlyList<PartyMatch> matches, bool readsCards, CancellationToken cancellationToken)
    {
        DebtFileRow[] unknown =
        [
            .. rows.Zip(matches)
                .Where(row => row.Second.Found.Count == 0 && row.First is { TaxId: not null, Name: not null })
                .Select(row => row.First),
        ];
        if (unknown.Length == 0)
        {
            return;
        }

        var named = await parties.MatchAsync(role, [.. unknown.Select(row => new PartyDescription(null, row.Name))], cancellationToken);
        foreach (var (row, match) in unknown.Zip(named))
        {
            SameNamedParty[] same =
            [
                .. match.Found.Where(party => !party.IsRetailBuyer)
                    .OrderByDescending(party => party.IsActive)
                    .Take(DebtFileRow.NamedColumns)
                    .Select(party => new SameNamedParty(party.Name, readsCards ? party.TaxId : null)),
            ];
            row.SameName = same.Length > 0 ? same : null;
        }
    }

    /// <summary>The rows of the file, once every column of it is settled; what was chosen for the columns is then kept for the next file.</summary>
    private async Task<Result<(IReadOnlyList<DebtFileRow> Rows, DebtFileTable Table)>> ParseAsync(
        PartyRole role, byte[] content, bool isCsv, ImportChoice said, CancellationToken cancellationToken)
    {
        var memory = await memories.ReadAsync(KindOf(role), cancellationToken);
        IReadOnlyList<ImportRemembered> chosen = [];
        var read = Opened(role, content, isCsv, said, memory, sheet =>
        {
            var choice = DebtFileReader.Complete(memory, sheet, said, role);
            var matches = DebtFileReader.Match(sheet, choice, role);
            var table = DebtFileReader.WithoutTotals(sheet, matches, choice, role);
            var rows = DebtFileReader.Read(table, matches, role);
            if (rows.IsFailure)
            {
                return Result.Failure<(IReadOnlyList<DebtFileRow>, DebtFileTable)>(rows.Error!);
            }

            chosen = DebtFileReader.New(memory, sheet, said, role);
            return Result.Success((rows.Value, new DebtFileTable(table.HeaderRow, table.LeftOut, choice.Remembers)));
        });

        // Before the rows are judged: the corrected file is read the same way without asking again.
        if (chosen.Count > 0)
        {
            await memories.SaveAsync(KindOf(role), chosen, cancellationToken);
        }

        return read;
    }

    private static string KindOf(PartyRole role) => role == PartyRole.Customer ? ImportKinds.CustomerDebts : ImportKinds.SupplierDebts;

    /// <summary>Reads the file in the one slot every import shares, and gives the slot back before anything is saved.</summary>
    private Result<T> Opened<T>(
        PartyRole role, byte[] content, bool isCsv, ImportChoice choice, ImportMemory memory, Func<ImportSheet, Result<T>> read)
    {
        if (!slot.TryTake())
        {
            return Result.Failure<T>(new Error("metadata.import_busy", "The server is reading another file; try again in a moment."));
        }

        try
        {
            var sheet = ImportFileReader.ReadTable(
                content, isCsv, DebtFileReader.Limits, choice, cell => DebtFileReader.IsColumn(cell, role) || memory.KnowsColumn(cell));
            return sheet.IsSuccess ? read(sheet.Value) : Result.Failure<T>(ForCaller(sheet.Error!));
        }
        finally
        {
            slot.Release();
        }
    }

    private static Error Refused(DebtFilePreview file) => new(
        "metadata.import_rows_invalid",
        "Some rows are not right, so nothing was loaded.",
        Extensions: new Dictionary<string, object?>
        {
            ["counts"] = DebtFileWire.Totals(file.Totals),
            ["rows"] = file.Rows
                .Where(row => row.Outcome == DebtOutcomes.Invalid)
                .Take(RefusedRows)
                .Select(row => new { row = row.Number, outcome = row.Outcome, errors = row.Errors })
                .ToList(),
        });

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
            // The transaction is rolled back, so nothing this attempt tracked may stay on the scope.
            db.ChangeTracker.Clear();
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

    private static string? Text(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "An uploaded file of old debts could not be read: {ExceptionType}")]
        public static partial void Unreadable(ILogger logger, string exceptionType);

        [LoggerMessage(Level = LogLevel.Error, Message = "A file of old debts stopped: {ExceptionType}")]
        public static partial void Stopped(ILogger logger, string exceptionType);
    }
}
