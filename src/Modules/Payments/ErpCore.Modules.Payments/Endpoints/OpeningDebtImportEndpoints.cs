using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Export;
using ErpCore.Infrastructure.Http;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Import;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Payments.Application.DebtFile;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Payments.Endpoints;

/// <summary>
/// Old debts from a file, the same three routes for customers and for suppliers: the template, a check that writes nothing, and the load.
/// The load is a route of its own because a retry key belongs to a method and a path: a key sent with a check must not answer for a load.
/// </summary>
internal static class OpeningDebtImportEndpoints
{
    private const string FileRules =
        "The body is the file itself, XLSX or CSV (UTF-8), at most 2 MB and 2000 rows, with the columns of the template or what other programs call them. A name or a tax ID column is needed, and the amount; a column whose name says nothing is 400 `metadata.import_header_invalid`, and so is a balance such as `Saldo`, which either side may owe, until `columns` says that it is the amount. "
        + Choice;

    /// <summary>How a person's matching is sent with a file.</summary>
    private const string Choice =
        "`columns=1:customer,2:amount,5:-` says which field a column is, by its number, and with `-` that it is not loaded; a column that is not in the list is read by its header. `headerRow=3` says which of the first ten rows holds the column names (without it they are looked for there; the rows above are never loaded). A row that only adds up the others, such as `Cəmi`, is not loaded unless `keepTotals=true`. Anything else there is 400 `metadata.import_choice_invalid`; a field such a file does not have is a column refused with `metadata.import_header_invalid`. What is chosen here is remembered for the company once every column is settled, so the next file of this kind with the same column names needs no choice; a choice that is sent always wins. ";

    private const string CustomerRules = FileRules
        + "A row names its customer by tax ID, or without one by the exact name, letter case aside; nobody or two is an error of the row, and no customer is created. A row with neither number nor date is the customer's one total: it gets the number `totalNumber` (by the country of the company) and the date `totalDate`, the day before the start date. A total and separate documents of one customer never stand together. ";

    private const string SupplierRules = FileRules
        + "A row names its supplier by tax ID, or without one by the exact name, letter case aside; nobody or two is an error of the row, and no supplier is created. A supplier has one opening debt, so its rows are added up, and numbers and dates of documents are not kept. ";

    private const string RowsRule =
        "`counts` holds `rows`, `toSave`, `empty` (rows that owe nothing), `invalid`, `filled` (rows that became a total), `parties` and `amount`, the sum of what a load saves. An error of a row has `field`, `column`, `code`, `message` and, where they help, `typed`, `rows` (other rows of the file), `nearest` (the one name that is close, only a hint) and `standing` (the sum already written, for a caller who may read it). ";

    public static RouteGroupBuilder MapOpeningDebtImport(this RouteGroupBuilder group)
    {
        Map(group, "/opening-debts/import", PartyRole.Customer, "old debts of customers", CustomerRules);
        Map(group, "/supplier-opening-debts/import", PartyRole.Supplier, "opening debts to suppliers", SupplierRules);
        return group;
    }

    private static void Map(RouteGroupBuilder group, string route, PartyRole role, string what, string rules)
    {
        group.MapGet(route + "/template", async (string? language, IOpeningDebtImport imports, CancellationToken cancellationToken) =>
            {
                var template = await imports.TemplateAsync(role, language, cancellationToken);
                return template.IsSuccess ? ExportWriter.File(template.Value) : PaymentsProblems.Failure(template.Error!);
            })
            .RequirePermission(PaymentsPermissions.Opening)
            .ScopeRefused()
            .WithSummary($"Downloads the workbook to fill in with {what}")
            .WithDescription("An XLSX with the columns of the file and a sheet that explains them. `language` is en, az, uk or pl (en for anything else).");

        group.MapPost(route, async (
                string? columns,
                string? headerRow,
                string? keepTotals,
                HttpRequest request,
                IOpeningDebtImport imports,
                CancellationToken cancellationToken) =>
            {
                var choice = ImportChoice.Parse(columns, null, headerRow, keepTotals);
                if (choice.IsFailure)
                {
                    return PaymentsProblems.Failure(choice.Error!);
                }

                var file = await FileAsync(request, cancellationToken);
                if (file.IsFailure)
                {
                    return PaymentsProblems.Failure(file.Error!);
                }

                var preview = await imports.PreviewAsync(role, file.Value.Content, file.Value.IsCsv, choice.Value, cancellationToken);
                return preview.IsSuccess
                    ? Results.Ok(DebtFileWire.Preview(preview.Value, role))
                    : PaymentsProblems.Failure(preview.Error!);
            })
            .LimitBody(DebtFileReader.MaxBytes, PaymentsProblems.Failure)
            .RequirePermission(PaymentsPermissions.Opening)
            .ScopeRefused()
            .WithSummary($"Checks a file of {what} and saves nothing")
            .WithDescription(rules + "Every row is answered with `outcome` new, empty or invalid. `headerRow` is the row the column names were read from, `totals` the total rows that are not loaded, and `remembered` is true when a column was read as it was chosen for an earlier file. " + RowsRule
                + "The company is asked first, as by a saving typed by hand: country, start date, closed period and VAT.");

        group.MapPost(route + "/apply", async (
                string? columns,
                string? headerRow,
                string? keepTotals,
                HttpRequest request,
                IOpeningDebtImport imports,
                CancellationToken cancellationToken) =>
            {
                if (PaymentsEndpoints.KeyMissing(request) is { } refused)
                {
                    return refused;
                }

                var choice = ImportChoice.Parse(columns, null, headerRow, keepTotals);
                if (choice.IsFailure)
                {
                    return PaymentsProblems.Failure(choice.Error!);
                }

                var file = await FileAsync(request, cancellationToken);
                if (file.IsFailure)
                {
                    return PaymentsProblems.Failure(file.Error!);
                }

                var load = await imports.ApplyAsync(role, file.Value.Content, file.Value.IsCsv, choice.Value, cancellationToken);
                return load.IsSuccess ? Loaded(load.Value) : PaymentsProblems.Failure(load.Error!);
            })
            .LimitBody(DebtFileReader.MaxBytes, PaymentsProblems.Failure)
            .RequirePermission(PaymentsPermissions.Opening)
            .ScopeRefused()
            .Idempotent<DebtFileLoad>("payments", Loaded)
            .WithSummary($"Loads a file of {what}, all of it or nothing")
            .WithDescription("Needs an `Idempotency-Key` header. " + rules
                + "The file is checked again; any invalid row is 422 `metadata.import_rows_invalid` with the first 100 of them, and nothing is loaded. A file without a debt is 400 `payments.opening_file_empty`. " + RowsRule
                + "A second load in the company while one runs is 409 `metadata.import_running`. When somebody writes a debt or changes a party during the load, nothing is loaded: the wrong rows are answered, or, with none, 409 `payments.opening_file_books_changed`. The key belongs to the route, not to the file: use a new one for another file, for other columns or after a refusal.");

        group.MapPost(route + "/columns", async (
                string? columns,
                string? headerRow,
                string? keepTotals,
                string? language,
                HttpRequest request,
                IOpeningDebtImport imports,
                CancellationToken cancellationToken) =>
            {
                var choice = ImportChoice.Parse(columns, null, headerRow, keepTotals);
                if (choice.IsFailure)
                {
                    return PaymentsProblems.Failure(choice.Error!);
                }

                var file = await FileAsync(request, cancellationToken);
                if (file.IsFailure)
                {
                    return PaymentsProblems.Failure(file.Error!);
                }

                var look = await imports.LookAsync(role, file.Value.Content, file.Value.IsCsv, language, choice.Value, cancellationToken);
                return look.IsSuccess ? Results.Ok(look.Value) : PaymentsProblems.Failure(look.Error!);
            })
            .LimitBody(DebtFileReader.MaxBytes, PaymentsProblems.Failure)
            .RequirePermission(PaymentsPermissions.Opening)
            .ScopeRefused()
            .WithSummary($"Says what the columns of a file of {what} would be, and saves nothing")
            .WithDescription("The body is the file itself, as for the check. `columns` lists each column with its number, header, up to three `samples`, the `field` it would be and what is wrong with it: `unknown`, `ambiguous`, `repeated`, `unnamed`, `balance` (either side may owe it, so it is the amount only when that is sent), or `not_kept` (a document number or date in a file of suppliers, which is read past). `fields` lists what a file may carry and what is `needed`; a name or a tax ID is needed as well, and either will do. `headerRow` is the row the column names are in, `firstRows` the first ten rows to pick another from, `totals` the rows that look like totals, and `remembered` is true when a column is as it was chosen for an earlier file. " + Choice + "`language` is en, az, uk or pl (en for anything else) for the labels.");
    }

    /// <summary>The answer to a load; the saving records exactly this into its key row, inside its own transaction.</summary>
    private static IResult Loaded(DebtFileLoad load) => Results.Ok(DebtFileWire.Load(load));

    private static async Task<Result<(byte[] Content, bool IsCsv)>> FileAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (ImportUpload.IsCsv(request.ContentType) is not { } isCsv)
        {
            return Result.Failure<(byte[], bool)>(ImportUpload.TypeUnsupported);
        }

        return await ImportUpload.ReadAsync(request.Body, DebtFileReader.MaxBytes, cancellationToken) is { } content
            ? Result.Success((content, isCsv))
            : Result.Failure<(byte[], bool)>(RequestBodyLimit.Refused(DebtFileReader.MaxBytes));
    }
}
