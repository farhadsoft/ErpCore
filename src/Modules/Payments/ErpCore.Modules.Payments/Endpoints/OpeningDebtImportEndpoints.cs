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
        "The body is the file itself, XLSX or CSV (UTF-8), at most 2 MB and 2000 rows, with the columns of the template or what other programs call them. ";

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

        group.MapPost(route, async (HttpRequest request, IOpeningDebtImport imports, CancellationToken cancellationToken) =>
            {
                var file = await FileAsync(request, cancellationToken);
                if (file.IsFailure)
                {
                    return PaymentsProblems.Failure(file.Error!);
                }

                var preview = await imports.PreviewAsync(role, file.Value.Content, file.Value.IsCsv, cancellationToken);
                return preview.IsSuccess
                    ? Results.Ok(DebtFileWire.Preview(preview.Value, role))
                    : PaymentsProblems.Failure(preview.Error!);
            })
            .LimitBody(DebtFileReader.MaxBytes, PaymentsProblems.Failure)
            .RequirePermission(PaymentsPermissions.Opening)
            .ScopeRefused()
            .WithSummary($"Checks a file of {what} and saves nothing")
            .WithDescription(rules + "Every row is answered with `outcome` new, empty or invalid. " + RowsRule
                + "The company is asked first, as by a saving typed by hand: country, start date, closed period and VAT.");

        group.MapPost(route + "/apply", async (HttpRequest request, IOpeningDebtImport imports, CancellationToken cancellationToken) =>
            {
                if (PaymentsEndpoints.KeyMissing(request) is { } refused)
                {
                    return refused;
                }

                var file = await FileAsync(request, cancellationToken);
                if (file.IsFailure)
                {
                    return PaymentsProblems.Failure(file.Error!);
                }

                var load = await imports.ApplyAsync(role, file.Value.Content, file.Value.IsCsv, cancellationToken);
                return load.IsSuccess ? Loaded(load.Value) : PaymentsProblems.Failure(load.Error!);
            })
            .LimitBody(DebtFileReader.MaxBytes, PaymentsProblems.Failure)
            .RequirePermission(PaymentsPermissions.Opening)
            .ScopeRefused()
            .Idempotent<DebtFileLoad>("payments", Loaded)
            .WithSummary($"Loads a file of {what}, all of it or nothing")
            .WithDescription("Needs an `Idempotency-Key` header. " + rules
                + "The file is checked again; any invalid row is 422 `metadata.import_rows_invalid` with the first 100 of them, and nothing is loaded. A file without a debt is 400 `payments.opening_file_empty`. " + RowsRule
                + "A second load in the company while one runs is 409 `metadata.import_running`. The key belongs to the route, not to the file: use a new one for another file or after a refusal.");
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
