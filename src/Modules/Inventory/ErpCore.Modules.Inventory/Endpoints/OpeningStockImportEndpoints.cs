using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Export;
using ErpCore.Infrastructure.Http;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Import;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Application.OpeningFile;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Inventory.Endpoints;

/// <summary>
/// Opening stock from a file: the template, a check that writes nothing, and the load. The load is a route of its own because a retry key
/// belongs to a method and a path: a key sent with a check must not answer for a load.
/// </summary>
internal static class OpeningStockImportEndpoints
{
    private const string FileRules =
        "The body is the file itself, XLSX or CSV (UTF-8), at most 2 MB and 2000 rows, one per warehouse and product, with the columns of the template. `asOf` (yyyy-MM-dd) dates all of it, from 2000-01-01 to today in the company's time zone. A quantity and a unit cost are rounded to four decimals. ";

    public static RouteGroupBuilder MapOpeningStockImport(this RouteGroupBuilder group)
    {
        group.MapGet("/opening-stock/import/template", async (
                string? language,
                ITenantProfileQuery profiles,
                CancellationToken cancellationToken) =>
                await profiles.GetCurrentAsync(cancellationToken) is { } company
                    ? ExportWriter.File(OpeningStockTemplate.Write(company.BaseCurrency, language))
                    : InventoryProblems.Failure(new Error("inventory.tenant_required", "Stock is posted inside a company.")))
            .RequirePermission(InventoryPermissions.Opening)
            .ScopeRefused()
            .WithSummary("Downloads the workbook to fill in with opening stock")
            .WithDescription("An XLSX with the columns of an opening stock file and a sheet that explains them. `language` is en, az, uk or pl (en for anything else).");

        group.MapPost("/opening-stock/import", async (
                DateOnly? asOf,
                HttpRequest request,
                IOpeningStockImport imports,
                CancellationToken cancellationToken) =>
            {
                var file = await FileAsync(request, cancellationToken);
                if (file.IsFailure)
                {
                    return InventoryProblems.Failure(file.Error!);
                }

                var preview = await imports.PreviewAsync(file.Value.Content, file.Value.IsCsv, asOf, cancellationToken);
                return preview.IsSuccess
                    ? new CostAwareResult(
                        StatusCodes.Status200OK,
                        seesCost => Results.Ok(OpeningStockImportWire.Preview(preview.Value, seesCost)))
                    : InventoryProblems.Failure(preview.Error!);
            })
            .LimitBody(OpeningFileReader.MaxBytes, InventoryProblems.Failure)
            .RequirePermission(InventoryPermissions.Opening)
            .ScopeRefused()
            .WithSummary("Checks a file of opening stock and saves nothing")
            .WithDescription(FileRules
                + "The answer lists every row as new, existing (loaded already with the same figures), empty (no stock) or invalid with its errors, the counts, and per warehouse the lines and the total cost. Costs are left out without inventory.cost.read.");

        group.MapPost("/opening-stock/import/apply", async (
                DateOnly? asOf,
                Guid? employeeId,
                HttpRequest request,
                IOpeningStockImport imports,
                CancellationToken cancellationToken) =>
            {
                var file = await FileAsync(request, cancellationToken);
                if (file.IsFailure)
                {
                    return InventoryProblems.Failure(file.Error!);
                }

                var load = await imports.ApplyAsync(file.Value.Content, file.Value.IsCsv, asOf, employeeId, cancellationToken);
                return load.IsSuccess ? Loaded(load.Value) : InventoryProblems.Failure(load.Error!);
            })
            .LimitBody(OpeningFileReader.MaxBytes, InventoryProblems.Failure)
            .RequirePermission(InventoryPermissions.Opening)
            .ScopeRefused()
            .Idempotent<OpeningFileLoad>("inventory", Loaded)
            .WithSummary("Loads a file of opening stock, all of it or nothing")
            .WithDescription(FileRules
                + "The file is checked again; any invalid row is 422 metadata.import_rows_invalid with the first 100 of them, and nothing is loaded. Otherwise the new rows are posted as one opening stock document per warehouse, and rows that are loaded already or have no stock are skipped; a file with nothing new answers 200 without documents. `employeeId` names the employee, by default the signed-in user's own. "
                + "A second load in the company while one runs is 409 metadata.import_running. An Idempotency-Key belongs to the route, not to the file: use a new one for another file, another date, or after a refusal.");

        return group;
    }

    /// <summary>The answer to a load; the load records exactly this into its key row, inside its own transaction.</summary>
    private static IResult Loaded(OpeningFileLoad load) =>
        new CostAwareResult(
            StatusCodes.Status200OK,
            seesCost => Results.Ok(OpeningStockImportWire.Load(load, seesCost)));

    private static async Task<Result<(byte[] Content, bool IsCsv)>> FileAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (ImportUpload.IsCsv(request.ContentType) is not { } isCsv)
        {
            return Result.Failure<(byte[], bool)>(ImportUpload.TypeUnsupported);
        }

        return await ImportUpload.ReadAsync(request.Body, OpeningFileReader.MaxBytes, cancellationToken) is { } content
            ? Result.Success((content, isCsv))
            : Result.Failure<(byte[], bool)>(RequestBodyLimit.Refused(OpeningFileReader.MaxBytes));
    }
}
