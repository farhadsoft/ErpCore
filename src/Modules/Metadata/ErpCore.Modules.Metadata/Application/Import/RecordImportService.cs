using System.Text.Json.Nodes;
using ErpCore.Infrastructure.Import;
using ErpCore.Infrastructure.Records;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ErpCore.Modules.Metadata.Application.Import;

/// <summary>
/// Loads the records of a file. A preview checks every row with the rules of a save and writes nothing. An apply checks the file again,
/// saves nothing when any row is bad, and otherwise creates the rows one by one through <see cref="RecordService"/>, each in its own
/// transaction as the form does; a row the company already has is skipped, so loading a file again adds only what is missing.
/// A supplier the company has as a customer, or the other way round, gets the missing role and nothing else.
///
/// A file holds names, tax IDs and phone numbers, and a parser's or the database's message can quote them: a failure is logged as the
/// type of the exception and the number of the row, never the exception itself.
/// </summary>
internal sealed partial class RecordImportService(
    RecordService records,
    RecordSchemas schemas,
    ITenantProfileQuery profiles,
    ITenantContext tenant,
    IServiceScopeFactory scopes,
    ImportLock importLock,
    ImportSlot slot,
    IImportMemory memories,
    ILogger<RecordImportService> logger)
{
    /// <summary>How many of the other rows with the same record a row names: a file of one row repeated would name every row in every row.</summary>
    private const int NamedDuplicates = 10;

    public async Task<Result<ImportReport>> RunAsync(
        ImportProfile profile,
        byte[] content,
        bool isCsv,
        bool apply,
        bool repeats,
        ImportChoice choice,
        CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<ImportReport>(new Error("metadata.tenant_required", "Records are written inside a company."));
        }

        await using var held = apply ? await importLock.TryAcquireAsync(tenantId, profile.Entity, cancellationToken) : null;
        if (apply && held is null)
        {
            return Result.Failure<ImportReport>(new Error(
                "metadata.import_running", "Another file is being loaded into this list; wait until it has finished."));
        }

        if (!slot.TryTake())
        {
            return Result.Failure<ImportReport>(Busy);
        }

        try
        {
            return await CheckAndSaveAsync(profile, content, isCsv, apply, repeats, choice, cancellationToken);
        }
        finally
        {
            slot.Release();
        }
    }

    /// <summary>The columns and the words of a file with what each would be, so a person can say it before the check. It writes nothing.</summary>
    public async Task<Result<ImportLook>> LookAsync(
        ImportProfile profile,
        byte[] content,
        bool isCsv,
        string? language,
        ImportChoice said,
        CancellationToken cancellationToken)
    {
        var schema = await schemas.GetForImportAsync(profile, cancellationToken);
        if (schema.IsFailure)
        {
            return Result.Failure<ImportLook>(schema.Error!);
        }

        var (chosen, _) = ImportTemplateTexts.For(language);
        var fields = new ImportFields(schema.Value.Definition, profile);
        if (fields.WordProblem(said) is { } wrong)
        {
            return Result.Failure<ImportLook>(wrong);
        }

        var provider = Provider(profile.Entity);
        var shown = new List<ImportLookField>();
        foreach (var field in fields.Loadable)
        {
            shown.Add(new ImportLookField(
                field.Name,
                field.Label(chosen),
                fields.IsNeeded(field, await provider.ChoicesAsync(field.Name, cancellationToken)),
                field.Options.Count == 0 ? null : [.. field.Options.Select(option => new ImportLookOption(option.Name, option.Label(chosen)))]));
        }

        var memory = await memories.ReadAsync(profile.Entity, cancellationToken);
        if (!slot.TryTake())
        {
            return Result.Failure<ImportLook>(Busy);
        }

        try
        {
            var read = Read(content, isCsv, said, fields, memory);
            if (read.IsFailure)
            {
                return Result.Failure<ImportLook>(read.Error!);
            }

            var choice = fields.Complete(memory, read.Value, said);
            var matches = fields.Suggest(fields.Match(read.Value.Header, choice, ImportMatch.WidthOf(read.Value)), choice);
            return Result.Success(ImportLook.Of(
                fields.WithoutTotals(read.Value, ImportSuggestion.Agreed(matches), choice),
                matches,
                shown,
                _ => true,
                (name, text) => ImportCells.OptionsOf(fields.All.Single(field => field.Name == name), text, choice) is [var only] ? only : null,
                fields.Elsewhere) with
            {
                Remembered = choice.Remembers,
            });
        }
        finally
        {
            slot.Release();
        }
    }

    private static Error Busy { get; } = new("metadata.import_busy", "The server is reading another file; try again in a moment.");

    private Result<ImportSheet> Read(byte[] content, bool isCsv, ImportChoice choice, ImportFields fields, ImportMemory memory)
    {
        var sheet = ImportFileReader.ReadTable(
            content, isCsv, ImportProfile.Limits, choice, cell => fields.IsColumn(cell) || memory.KnowsColumn(cell));
        return sheet.IsSuccess ? sheet : Result.Failure<ImportSheet>(ForCaller(sheet.Error!));
    }

    private async Task<Result<ImportReport>> CheckAndSaveAsync(
        ImportProfile profile,
        byte[] content,
        bool isCsv,
        bool apply,
        bool repeats,
        ImportChoice choice,
        CancellationToken cancellationToken)
    {
        var progress = new Progress();
        try
        {
            var check = await CheckAsync(profile, content, isCsv, repeats, choice, progress, cancellationToken);
            if (check.IsFailure)
            {
                return Result.Failure<ImportReport>(check.Error!);
            }

            var preview = new ImportReport(false, [.. check.Value.Rows.Select(row => row.Report)], check.Value.NewGroups)
            {
                HeaderRow = check.Value.Sheet.HeaderRow,
                Totals = check.Value.Sheet.LeftOut,
                Remembered = check.Value.Remembers,
            };
            if (!apply)
            {
                return Result.Success(preview);
            }

            return check.Value.Rows.Any(row => row.Report.Outcome == ImportOutcomes.Invalid)
                ? Result.Failure<ImportReport>(new Error(
                    "metadata.import_rows_invalid",
                    "Some rows are not right, so nothing was saved.",
                    Extensions: new Dictionary<string, object?> { ["counts"] = preview.Counts, ["rows"] = preview.Rows }))
                : Result.Success(await SaveAsync(profile, check.Value.Rows, progress, cancellationToken) with
                {
                    HeaderRow = preview.HeaderRow,
                    Totals = preview.Totals,
                    Remembered = preview.Remembered,
                });
        }
        catch (Exception exception) when (!(exception is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            Log.Stopped(logger, profile.Entity, progress.Row, exception.GetType().Name);
            var done = new ImportReport(apply, progress.Done, []);
            return Result.Failure<ImportReport>(new Error(
                "metadata.import_stopped",
                "The import stopped because of a server error. Load the same file again to finish it: what was saved is not added twice.",
                Extensions: new Dictionary<string, object?> { ["counts"] = done.Counts, ["row"] = progress.Row }));
        }
    }

    private async Task<Result<CheckedFile>> CheckAsync(
        ImportProfile profile,
        byte[] content,
        bool isCsv,
        bool repeats,
        ImportChoice said,
        Progress progress,
        CancellationToken cancellationToken)
    {
        var schema = await schemas.GetForImportAsync(profile, cancellationToken);
        if (schema.IsFailure)
        {
            return Result.Failure<CheckedFile>(schema.Error!);
        }

        var fields = new ImportFields(schema.Value.Definition, profile);
        var memory = await memories.ReadAsync(profile.Entity, cancellationToken);
        var read = Read(content, isCsv, said, fields, memory);
        if (read.IsFailure)
        {
            return Result.Failure<CheckedFile>(read.Error!);
        }

        var company = await profiles.GetCurrentAsync(cancellationToken)
            ?? throw new InvalidOperationException("The company of the request has no profile.");
        var choice = fields.Complete(memory, read.Value, said);
        var width = ImportMatch.WidthOf(read.Value);
        var columns = fields.Bind(read.Value.Header, choice, width, read.Value.HeaderRow);
        if (columns.IsFailure)
        {
            return Result.Failure<CheckedFile>(columns.Error!);
        }

        // Before the rows are judged: the corrected file is read the same way without asking again.
        await memories.SaveAsync(profile.Entity, fields.New(memory, read.Value, said), cancellationToken);

        var sheet = fields.WithoutTotals(read.Value, fields.Match(read.Value.Header, choice, width), choice);

        var provider = Provider(profile.Entity);
        var rows = new List<(ImportRow Row, JsonObject Data, string? Folder, List<ImportRowError> Errors)>(sheet.Rows.Count);
        foreach (var row in sheet.Rows)
        {
            progress.Row = row.Number;
            var errors = new List<ImportRowError>();
            var data = Values(row, columns.Value, choice, company.BaseCurrency, errors, (field, values) => provider.DigitsOf(field, values, company.CountryCode));
            var folder = TakeFolder(data, profile);
            var check = await provider.CheckAsync(data, company.CountryCode, cancellationToken);
            foreach (var problem in check.Problems)
            {
                Add(errors, problem, columns.Value);
            }

            if (await records.ValidateAsync(schema.Value, check.Data, cancellationToken) is { } invalid)
            {
                Add(errors, invalid, columns.Value);
            }

            NameChoices(errors, row, columns.Value, choice);
            rows.Add((row, check.Data, folder, errors));
        }

        progress.Row = null;
        var matches = await provider.FindExistingAsync([.. rows.Select(row => row.Data)], cancellationToken);

        // A record the company has is left as it is, so its path makes no folder and is not judged.
        int[] placed = [.. Enumerable.Range(0, rows.Count).Where(index => rows[index].Folder is not null && matches[index].Existing is null)];
        IReadOnlyList<string> missing = [];
        if (placed.Length > 0)
        {
            var folders = await provider.FoldersAsync([.. placed.Select(index => rows[index].Folder!)], create: false, cancellationToken);
            missing = folders.Missing;
            foreach (var (index, folder) in placed.Zip(folders.Folders))
            {
                if (folder.Problem is { } refused)
                {
                    Add(rows[index].Errors, refused, columns.Value);
                }
            }
        }

        // A product has one row: only a list of documents names the same party again and again.
        var same = repeats && profile.Entity != "product"
            ? RepeatedParties.Find([.. rows.Select(row => (Text(row.Data, profile.Key), Text(row.Data, "name")))], matches)
            : null;
        List<CheckedRow?> judged =
        [
            .. rows.Select((row, index) =>
            {
                var match = matches[index];
                if (match.Problem is { } problem)
                {
                    Add(row.Errors, problem, columns.Value);
                }

                if (same is null && match.SameRows.Count > 0)
                {
                    int[] others = [.. match.SameRows.Take(NamedDuplicates).Select(other => rows[other].Row.Number)];
                    row.Errors.Add(new ImportRowError(
                        null, null, "metadata.import_duplicate_row", $"The file holds this record more than once: rows {string.Join(", ", others)}.", Rows: others));
                }

                // Not the refusal above: each row of this file is a document, so none of them is one to delete.
                if (same?[index].Unclear is { Count: > 0 } unclear)
                {
                    int[] others = [.. unclear.Take(NamedDuplicates).Select(other => rows[other].Row.Number)];
                    row.Errors.Add(new ImportRowError(
                        profile.Key,
                        columns.Value.Index().First(column => column.Item?.Name == profile.Key).Index + 1,
                        "metadata.import_tax_id_needed",
                        $"The row has no tax ID, and rows with a tax ID have the same name: {string.Join(", ", others)}. Write the right tax ID in this row.",
                        Rows: others));
                }

                if (same?[index].OtherNames is { Count: > 0 } renamed)
                {
                    int[] others = [.. renamed.Take(NamedDuplicates).Select(other => rows[other].Row.Number)];
                    var taxId = ImportCellRules.Typed(Text(row.Data, profile.Key));
                    string[] names =
                    [
                        .. renamed.Prepend(index).Select(other => Text(rows[other].Data, "name")!)
                            .DistinctBy(ImportText.Fold)
                            .Take(NamedDuplicates)
                            .Select(name => ImportCellRules.Typed(name)!),
                    ];
                    row.Errors.Add(new ImportRowError(
                        "name",
                        columns.Value.Index().First(column => column.Item?.Name == "name").Index + 1,
                        "metadata.import_two_names",
                        $"The tax ID {taxId} has different names in the file: {string.Join("; ", names)}. Write one name in all its rows, or correct the tax ID. See rows {string.Join(", ", others)}.",
                        Rows: others,
                        Typed: taxId,
                        Meant: names));
                }

                var warnings = new List<ImportRowError>();
                foreach (var note in match.Notes)
                {
                    var said = note.Refuses ? row.Errors : warnings;
                    int[] others = [.. note.Rows.Take(NamedDuplicates).Select(other => rows[other].Row.Number)];

                    // Not through Add: what a note says stands beside whatever else is wrong with the same field.
                    var field = note.Error.Fields?.Keys.FirstOrDefault()?.TrimStart('/');
                    var column = columns.Value.Index().FirstOrDefault(column => column.Item?.Name == field, (-1, null)).Index;
                    said.Add(new ImportRowError(
                        field,
                        column < 0 ? null : column + 1,
                        note.Error.Code,
                        note.Error.Message,
                        Rows: others.Length > 0 ? others : null,
                        Products: note.Error.Extensions?.GetValueOrDefault("products"),
                        Total: note.Error.Extensions?.GetValueOrDefault("total"),
                        Article: note.Error.Extensions?.GetValueOrDefault("article"),
                        Card: note.Error.Extensions?.GetValueOrDefault("card")));
                }

                var outcome = row.Errors.Count > 0
                    ? ImportOutcomes.Invalid
                    : match.Joins is not null
                        ? ImportOutcomes.Role
                        : match.Existing is null ? ImportOutcomes.New : ImportOutcomes.Existing;
                if (outcome != ImportOutcomes.Invalid && same is not null && same[index].First != index)
                {
                    return null;
                }

                return new CheckedRow(
                    new ImportRowReport(row.Row.Number, outcome, Text(row.Data, "name"), Text(row.Data, profile.Key), match.Existing ?? match.Joins?.Record, row.Errors)
                    {
                        ExistingName = match.Joins?.Name,
                        Warnings = warnings,
                        Kind = match.Existing is null && match.Joins is null ? Text(row.Data, "kind") : null,
                    },
                    row.Data,
                    row.Folder);
            }),
        ];

        // Counted once every row is judged: a wrong row of the party is listed by itself.
        int? LeftOut(int first) =>
            same?.Index().Count(other => judged[other.Index] is null && other.Item.First == first) is > 0 and var further ? further : null;

        return Result.Success(new CheckedFile(
            sheet,
            [.. judged.Select((row, index) => row is null ? null : row with { Report = row.Report with { Repeats = LeftOut(index) } }).OfType<CheckedRow>()],
            missing,
            choice.Remembers));
    }

    /// <summary>
    /// Takes the folder's path out of the row: the record stores the folder's id, so the module's check and the definition's never see
    /// the path.
    /// </summary>
    private static string? TakeFolder(JsonObject data, ImportProfile profile)
    {
        if (profile.Folder is not { } field || Text(data, field) is not { } path)
        {
            return null;
        }

        data.Remove(field);
        return path;
    }

    /// <summary>The row's cells as the record API takes them; an empty cell is a field the row leaves out.</summary>
    private static JsonObject Values(
        ImportRow row,
        IReadOnlyList<ImportField?> columns,
        ImportChoice choice,
        Currency currency,
        List<ImportRowError> errors,
        Func<string, JsonObject, int?> digitsOf)
    {
        var data = new JsonObject();
        var codes = new List<(string Field, int Column, ImportCell Cell)>();
        for (var index = 0; index < row.Cells.Count; index++)
        {
            var cell = row[index];
            if (cell.IsEmpty || choice.Column(index) == ImportChoice.NotLoaded)
            {
                continue;
            }

            if (index >= columns.Count || columns[index] is not { } field)
            {
                errors.Add(new ImportRowError(
                    null, index + 1, ImportCellRules.WithoutHeader.Code, ImportCellRules.WithoutHeader.Message));
                continue;
            }

            // Kept even where it is refused below: the row shows what the cell holds, and is not taken for one without a code.
            if (field.IsTextOnly && ImportCellRules.Unreadable(cell) is null && ImportCellRules.CodeText(cell) is { } code && code.All(char.IsAsciiDigit))
            {
                data[field.Name] = code;
                codes.Add((field.Name, index + 1, cell));
                continue;
            }

            var (value, problem) = ImportCells.Read(field, cell, currency, choice);
            if (problem is null)
            {
                data[field.Name] = value;
            }
            else
            {
                var meant = problem.Extensions?.GetValueOrDefault("meant") as IReadOnlyList<string>;
                errors.Add(new ImportRowError(
                    field.Name, index + 1, problem.Code, problem.Message, Typed: meant is null ? null : cell.Text, Meant: meant));
            }
        }

        // After the row's other cells: its country and kind say how long its tax ID is.
        foreach (var (field, column, cell) in codes)
        {
            var needs = digitsOf(field, data);
            if (cell.Text.Length < needs)
            {
                // Only a number cell has lost its zeros; a text may be a digit short for any reason.
                var number = cell.Kind == ImportCellKind.Number;
                errors.Add(new ImportRowError(
                    field,
                    column,
                    number ? "metadata.import_cell_digits" : "metadata.import_text_digits",
                    $"The cell has {cell.Text.Length} digits and needs {needs}. "
                    + (number
                        ? "A spreadsheet drops the zeros a number starts with: format this column as text and write the whole number again."
                        : "Write the whole number, with the zeros it starts with."),
                    Typed: cell.Text,
                    Needs: needs));
            }
            else if (needs is null && cell.Kind == ImportCellKind.Number)
            {
                errors.Add(new ImportRowError(field, column, ImportCellRules.LostZeros.Code, ImportCellRules.LostZeros.Message));
            }
        }

        return data;
    }

    /// <summary>
    /// Says what a cell holds that is none of its field's choices, and which ones there are. A VAT rate is no list of the definition,
    /// so only what was written is said here: the rates a company offers are the screen's to name.
    /// </summary>
    private static void NameChoices(
        List<ImportRowError> errors, ImportRow row, IReadOnlyList<ImportField?> columns, ImportChoice choice)
    {
        for (var index = 0; index < errors.Count; index++)
        {
            if (errors[index].Column is not { } column
                || column > columns.Count
                || columns[column - 1] is not { } field
                || row[column - 1].IsEmpty)
            {
                continue;
            }

            var text = row[column - 1].Text;
            if (field.Options.Count > 0 && ImportCells.OptionsOf(field, text, choice).Count != 1)
            {
                errors[index] = errors[index] with
                {
                    Typed = ImportCellRules.Typed(text),
                    Allowed = [.. field.Options.Select(option => option.Name)],
                };
            }
            else if (field.Type == "boolean" && errors[index].Code == "metadata.record_invalid")
            {
                errors[index] = errors[index] with { Typed = ImportCellRules.Typed(text), Allowed = ["yes", "no"] };
            }
            else if (errors[index].Code is "catalog.vat_rate_invalid" or "catalog.vat_rate_disabled")
            {
                errors[index] = errors[index] with { Typed = ImportCellRules.Typed(text) };
            }
        }
    }

    /// <summary>
    /// Creates the new rows. Each has a service scope of its own: the module's context starts empty for it, and its messages go out with
    /// its own transaction (a message context sends the messages of its first save only).
    /// </summary>
    private async Task<ImportReport> SaveAsync(
        ImportProfile profile,
        IReadOnlyList<CheckedRow> rows,
        Progress progress,
        CancellationToken cancellationToken)
    {
        var entity = profile.Entity;

        // The folders of all new rows are made first and in one transaction. A load that stops later leaves some of them empty, and
        // the next load finds them by their names.
        var folders = new Dictionary<CheckedRow, RecordFolder>(ReferenceEqualityComparer.Instance);
        IReadOnlyList<string> made = [];
        CheckedRow[] placed = [.. rows.Where(row => row.Folder is not null && row.Report.Outcome == ImportOutcomes.New)];
        if (placed.Length > 0)
        {
            await using var scope = Scope();
            var provider = scope.ServiceProvider.GetRequiredService<RecordService>().Provider(entity)!;
            var answer = await provider.FoldersAsync([.. placed.Select(row => row.Folder!)], create: true, cancellationToken);
            made = answer.Missing;
            foreach (var (row, folder) in placed.Zip(answer.Folders))
            {
                folders.Add(row, folder);
            }
        }

        foreach (var row in rows)
        {
            var (report, data, _) = row;
            progress.Row = report.Number;
            if (report.Outcome == ImportOutcomes.Existing)
            {
                progress.Done.Add(report with { Outcome = ImportOutcomes.Skipped });
                continue;
            }

            if (report.Outcome == ImportOutcomes.Role)
            {
                progress.Done.Add(await JoinAsync(entity, report, cancellationToken));
                continue;
            }

            if (folders.TryGetValue(row, out var folder))
            {
                // The tree changed since the check, and the row's path no longer says one folder.
                if (folder.Problem is { } moved)
                {
                    var errors = new List<ImportRowError>();
                    Add(errors, moved, []);
                    progress.Done.Add(report with { Outcome = ImportOutcomes.Failed, Errors = errors });
                    continue;
                }

                data[profile.Folder!] = folder.Id;
            }

            await using var scope = Scope();
            var created = await scope.ServiceProvider.GetRequiredService<RecordService>()
                .CreateAsync(entity, (JsonObject)data.DeepClone(), cancellationToken, file: profile);
            progress.Done.Add(created.IsSuccess
                ? report with { Outcome = ImportOutcomes.Created }
                : await RefusedAsync(entity, report, data, created.Error!, cancellationToken));
        }

        return new ImportReport(true, progress.Done, made);
    }

    /// <summary>Gives the record the company has the role this file is of; one that got it in between is skipped like any other.</summary>
    private async Task<ImportRowReport> JoinAsync(string entity, ImportRowReport report, CancellationToken cancellationToken)
    {
        await using var scope = Scope();
        var provider = scope.ServiceProvider.GetRequiredService<RecordService>().Provider(entity)!;
        var joined = await provider.JoinAsync(report.Existing!.Id, cancellationToken);
        if (joined.IsSuccess)
        {
            return report with { Outcome = joined.Value ? ImportOutcomes.RoleAdded : ImportOutcomes.Skipped };
        }

        var errors = new List<ImportRowError>();
        Add(errors, joined.Error!, []);
        return report with { Outcome = ImportOutcomes.Failed, Errors = errors };
    }

    /// <summary>
    /// A row that passed the check and was refused by the save. When someone created the record in between, the company has it and the row is
    /// skipped like any other it has; a tax ID the other role took in between, and every other refusal, is a failed row: the check did not show that
    /// a role would be added.
    /// </summary>
    private async Task<ImportRowReport> RefusedAsync(
        string entity,
        ImportRowReport report,
        JsonObject data,
        Error refusal,
        CancellationToken cancellationToken)
    {
        var reason = refusal;
        if (refusal.Code is "catalog.code_taken" or "catalog.article_taken" or "parties.tax_id_taken")
        {
            await using var scope = Scope();
            var provider = scope.ServiceProvider.GetRequiredService<RecordService>().Provider(entity)!;
            var match = (await provider.FindExistingAsync([data], cancellationToken))[0];
            if (match.Existing is not null)
            {
                return report with { Outcome = ImportOutcomes.Skipped, Existing = match.Existing };
            }

            reason = match.Problem ?? match.Joins?.Otherwise ?? refusal;
        }

        var errors = new List<ImportRowError>();
        Add(errors, reason, []);
        return report with { Outcome = ImportOutcomes.Failed, Errors = errors };
    }

    private AsyncServiceScope Scope()
    {
        var scope = scopes.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TenantContext>();
        context.Current = tenant.Current;
        context.UserId = tenant.UserId;
        return scope;
    }

    private IRecordProvider Provider(string entity) =>
        records.Provider(entity) ?? throw new InvalidOperationException($"'{entity}' has no module that stores it.");

    /// <summary>
    /// Adds a problem to its row, one entry per field. The first problem of a field stands: a cell that could not be read, then the
    /// module's own words, then the definition's, so one mistake is not told three times. The schema also reports on the row as a whole
    /// that one of its fields is wrong; that says nothing next to the field itself.
    /// </summary>
    private static void Add(List<ImportRowError> errors, Error problem, IReadOnlyList<ImportField?> columns)
    {
        // A save refused because of products that stand in the way keeps their names for the page.
        if (problem.Extensions?.GetValueOrDefault("products") is { } products && problem.Fields is { Count: > 0 } named)
        {
            var field = named.Keys.First().TrimStart('/');
            var column = columns.Index().FirstOrDefault(column => column.Item?.Name == field, (-1, null)).Index;
            errors.Add(new ImportRowError(
                field,
                column < 0 ? null : column + 1,
                problem.Code,
                problem.Message,
                Products: products,
                Total: problem.Extensions.GetValueOrDefault("total"),
                Article: problem.Extensions.GetValueOrDefault("article")));
            return;
        }

        if (problem.Fields is not { Count: > 0 } fields)
        {
            errors.Add(new ImportRowError(null, null, problem.Code, problem.Message));
            return;
        }

        var rules = problem.Extensions?.GetValueOrDefault("fieldRules") as IReadOnlyDictionary<string, object?>;
        foreach (var (pointer, messages) in fields)
        {
            var name = pointer.TrimStart('/').Split('/')[0];
            if (name.Length == 0 && fields.Count > 1)
            {
                continue;
            }

            if (errors.Any(error => error.Field == name))
            {
                continue;
            }

            var column = columns.Index().FirstOrDefault(column => column.Item?.Name == name, (-1, null)).Index;
            errors.Add(new ImportRowError(
                name, column < 0 ? null : column + 1, problem.Code, string.Join("; ", messages), rules?.GetValueOrDefault(pointer)));
        }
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

    private static string? Text(JsonObject data, string name) =>
        data[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>A checked file: its rows, and the folders its new rows name that the company does not have.</summary>
    private sealed record CheckedFile(
        ImportSheet Sheet, IReadOnlyList<CheckedRow> Rows, IReadOnlyList<string> NewGroups, bool Remembers);

    /// <summary>A checked row, the completed values a save would store, and the folder's path the file gives it.</summary>
    private sealed record CheckedRow(ImportRowReport Report, JsonObject Data, string? Folder);

    /// <summary>How far an import got, for the answer and the log when it stops.</summary>
    private sealed class Progress
    {
        public int? Row { get; set; }

        public List<ImportRowReport> Done { get; } = [];
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "An uploaded file could not be read: {ExceptionType}")]
        public static partial void Unreadable(ILogger logger, string exceptionType);

        [LoggerMessage(Level = LogLevel.Error, Message = "The import of {Entity} records stopped at row {Row}: {ExceptionType}")]
        public static partial void Stopped(ILogger logger, string entity, int? row, string exceptionType);
    }
}
