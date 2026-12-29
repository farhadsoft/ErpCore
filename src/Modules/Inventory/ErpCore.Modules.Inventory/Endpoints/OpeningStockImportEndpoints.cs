using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Export;
using ErpCore.Infrastructure.Http;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Import;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Application.OpeningFile;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Sales.Contracts;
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
        "The body is the file itself, XLSX or CSV (UTF-8), at most 2 MB and 2000 rows, one per warehouse, product and characteristic value, with the columns of the template. A company that uses characteristics names the value on every row of a tracked product that has a quantity; a value the product does not have yet is created by the load. `asOf` (yyyy-MM-dd) is the shop's or warehouse's first day, from 2000-01-01 to today in the company's time zone: the file says what there was at its start. The book at that date is every movement dated before it and every opening stock document that is not cancelled; only what the file has more than the book is added. A quantity and a unit cost are rounded to four decimals. ";

    public static RouteGroupBuilder MapOpeningStockImport(this RouteGroupBuilder group)
    {
        group.MapGet("/opening-stock/import/template", async (
                string? language,
                ITenantProfileQuery profiles,
                IOpeningStockImport imports,
                IVatStatusQuery vatStatus,
                IClock clock,
                CancellationToken cancellationToken) =>
                await profiles.GetCurrentAsync(cancellationToken) is { } company
                    ? ExportWriter.File(OpeningStockTemplate.Write(
                        company.BaseCurrency,
                        language,
                        await imports.UsesCharacteristicsAsync(cancellationToken),
                        await vatStatus.IsPayerOnAsync(CompanyTime.Today(clock.UtcNow, company.TimeZone), cancellationToken)))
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
                + "The answer lists every row as new (to be added), existing (the book holds that quantity; costDiffers says the cost is another one), empty, invalid with its errors, or not booked: not_received (sent here before the date and not taken in before it), more (the book holds more than the file), below_zero, counted (on or after the date), later_opening, no_cost (pieces in the book without a cost), no_value (the row names a value and the book holds the product without one). Each row has the file's quantity, book, toAdd and movedSince (the movements on or after the date), each warehouse their totals, and notInFile the products the book holds and the file does not name (at most 2000 of notInFileCount). A row for which a load would create a series has newCharacteristic. Costs and costDiffers are left out without inventory.cost.read. An error's typed is the start of what the cell holds; without that right it is left out for a cell of the cost column or of a column with no name.");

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
                + "The file is checked again; any invalid row is 422 metadata.import_rows_invalid with the first 100 of them, and nothing is loaded. Otherwise what the new rows add is posted as one opening stock document per warehouse, dated asOf, each movement on the later of asOf and the product's last movement there; the other rows are counted in the answer and not booked, and a file with nothing to add answers 200 without documents. `employeeId` names the employee, by default the signed-in user's own. "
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
