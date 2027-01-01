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
        "The body is the file itself, XLSX or CSV (UTF-8), at most 2 MB and 2000 rows, one per warehouse, product and characteristic value, with the columns of the template. A company that uses characteristics names the value on every row of a tracked product that has a quantity; a value the product does not have yet is created by the load. `asOf` (yyyy-MM-dd) is the shop's or warehouse's first day, from 2000-01-01 to today in the company's time zone: the file says what there was at its start. The book at that date is every movement dated before it and every opening stock document that is not cancelled; only what the file has more than the book is added. A quantity and a unit cost are rounded to four decimals. "
        + Choice
        + "`warehouseId` is the active warehouse a file without a warehouse column is about (404 inventory.warehouse_not_found); a file with that column says it row by row, by the warehouse's code or name (an error names the codes there are in warehouses). ";

    /// <summary>How a person's matching is sent with a file.</summary>
    private const string Choice =
        "`columns=1:code,2:name,5:-` says which field a column is, by its number, and with `-` that it is not loaded; a column that is not in the list is read by its header. `headerRow=3` says which of the first ten rows holds the column names (without it they are looked for there; the rows above are never loaded). A row that only adds up the others, such as `Cəmi`, is not loaded unless `keepTotals=true`. Anything else there is 400 metadata.import_choice_invalid. What is chosen here is remembered for the company once every column is settled, so the next file of this kind with the same column names needs no choice; a choice that is sent always wins. ";

    public static RouteGroupBuilder MapOpeningStockImport(this RouteGroupBuilder group)
    {
        group.MapGet("/opening-stock/import/template", async (
                string? language,
                Guid? warehouseId,
                int? part,
                ITenantProfileQuery profiles,
                IOpeningStockImport imports,
                IOpeningStockGoods goods,
                IVatStatusQuery vatStatus,
                IClock clock,
                CancellationToken cancellationToken) =>
            {
                if (await profiles.GetCurrentAsync(cancellationToken) is not { } company)
                {
                    return InventoryProblems.Failure(new Error("inventory.tenant_required", "Stock is posted inside a company."));
                }

                OpeningGoods? filled = null;
                if (warehouseId is { } warehouse)
                {
                    var read = await goods.ReadAsync(warehouse, part ?? 1, cancellationToken);
                    if (read.IsFailure)
                    {
                        return InventoryProblems.Failure(read.Error!);
                    }

                    filled = read.Value;
                }

                return ExportWriter.File(OpeningStockTemplate.Write(
                    company.BaseCurrency,
                    language,
                    await imports.UsesCharacteristicsAsync(cancellationToken),
                    await vatStatus.IsPayerOnAsync(CompanyTime.Today(clock.UtcNow, company.TimeZone), cancellationToken),
                    filled));
            })
            .RequirePermission(InventoryPermissions.Opening)
            .ScopeRefused()
            .WithSummary("Downloads the workbook to fill in with opening stock")
            .WithDescription("An XLSX with the columns of an opening stock file and a sheet that explains them. `language` is en, az, uk or pl (en for anything else). With `warehouseId`, an active warehouse, the file has a row for each of the company's active goods: that warehouse's code, the product's code, name and unit, and the cost of the cost list today where there is one, in the company's currency and only for a caller with inventory.cost.read. The quantity is left empty. A file has at most 2000 rows; `part`, from 1, asks for the next one, and /opening-stock/import/goods says how many there are. 404 inventory.warehouse_not_found, 400 inventory.opening_template_part.");

        group.MapGet("/opening-stock/import/goods", async (IOpeningStockGoods goods, CancellationToken cancellationToken) =>
                Results.Ok(await goods.CountAsync(cancellationToken)))
            .RequirePermission(InventoryPermissions.Opening)
            .ScopeRefused()
            .WithSummary("Counts the goods a filled opening stock template would have")
            .WithDescription("`goods` is how many active goods the company has, `rowsPerFile` how many of them one template holds, and `files` how many templates they take, at least 1.");

        group.MapPost("/opening-stock/import", async (
                DateOnly? asOf,
                string? columns,
                string? headerRow,
                string? keepTotals,
                Guid? warehouseId,
                HttpRequest request,
                IOpeningStockImport imports,
                CancellationToken cancellationToken) =>
            {
                var choice = ImportChoice.Parse(columns, null, headerRow, keepTotals);
                if (choice.IsFailure)
                {
                    return InventoryProblems.Failure(choice.Error!);
                }

                var file = await FileAsync(request, cancellationToken);
                if (file.IsFailure)
                {
                    return InventoryProblems.Failure(file.Error!);
                }

                var preview = await imports.PreviewAsync(file.Value.Content, file.Value.IsCsv, asOf, new(choice.Value, warehouseId), cancellationToken);
                return preview.IsSuccess
                    ? new CostAwareResult(
                        StatusCodes.Status200OK,
                        seesCost => Results.Ok(OpeningStockImportWire.Preview(preview.Value, seesCost)))
                    : InventoryProblems.Failure(preview.Error!);
            })
            .LimitBody(OpeningFileReader.MaxBytes, InventoryProblems.Failure)
            .RequirePermission(InventoryPermissions.Opening)
            .ScopeRefused()
            .WithSummary("Checks a file of opening stock and loads nothing")
            .WithDescription(FileRules
                + "The answer lists every row as new (to be added), existing (the book holds that quantity; costDiffers says the cost is another one), empty, invalid with its errors, or not booked: not_received (sent here before the date and not taken in before it), more (the book holds more than the file), below_zero, counted (on or after the date), later_opening, no_cost (pieces in the book without a cost), no_value (the row names a value and the book holds the product without one). Each row has the file's quantity, book, toAdd and movedSince (the movements on or after the date), each warehouse their totals, and notInFile the products the book holds and the file does not name (at most 2000 of notInFileCount). `headerRow` is the row the column names were read from and `totals` the total rows that are not loaded; `remembered` is true when a column was read as it was chosen for an earlier file. A row for which a load would create a series has newCharacteristic. Costs and costDiffers are left out without inventory.cost.read. An error's typed is the start of what the cell holds; without that right it is left out for a cell of the cost column or of a column with no name.");

        group.MapPost("/opening-stock/import/apply", async (
                DateOnly? asOf,
                Guid? employeeId,
                string? columns,
                string? headerRow,
                string? keepTotals,
                Guid? warehouseId,
                HttpRequest request,
                IOpeningStockImport imports,
                CancellationToken cancellationToken) =>
            {
                var choice = ImportChoice.Parse(columns, null, headerRow, keepTotals);
                if (choice.IsFailure)
                {
                    return InventoryProblems.Failure(choice.Error!);
                }

                var file = await FileAsync(request, cancellationToken);
                if (file.IsFailure)
                {
                    return InventoryProblems.Failure(file.Error!);
                }

                var load = await imports.ApplyAsync(file.Value.Content, file.Value.IsCsv, asOf, employeeId, new(choice.Value, warehouseId), cancellationToken);
                return load.IsSuccess ? Loaded(load.Value) : InventoryProblems.Failure(load.Error!);
            })
            .LimitBody(OpeningFileReader.MaxBytes, InventoryProblems.Failure)
            .RequirePermission(InventoryPermissions.Opening)
            .ScopeRefused()
            .Idempotent<OpeningFileLoad>("inventory", Loaded)
            .WithSummary("Loads a file of opening stock, all of it or nothing")
            .WithDescription(FileRules
                + "The file is checked again; any invalid row is 422 metadata.import_rows_invalid with the first 100 of them, and nothing is loaded. Otherwise what the new rows add is posted as one opening stock document per warehouse, dated asOf, each movement on the later of asOf and the product's last movement there; the other rows are counted in the answer and not booked, and a file with nothing to add answers 200 without documents. `employeeId` names the employee, by default the signed-in user's own. "
                + "A second load in the company while one runs is 409 metadata.import_running. An Idempotency-Key belongs to the route, not to the file: use a new one for another file, another date, other columns or another warehouse, or after a refusal.");

        group.MapPost("/opening-stock/import/columns", async (
                string? columns,
                string? headerRow,
                string? keepTotals,
                string? language,
                HttpRequest request,
                IOpeningStockImport imports,
                CancellationToken cancellationToken) =>
            {
                var choice = ImportChoice.Parse(columns, null, headerRow, keepTotals);
                if (choice.IsFailure)
                {
                    return InventoryProblems.Failure(choice.Error!);
                }

                var file = await FileAsync(request, cancellationToken);
                if (file.IsFailure)
                {
                    return InventoryProblems.Failure(file.Error!);
                }

                var look = await imports.LookAsync(file.Value.Content, file.Value.IsCsv, language, choice.Value, cancellationToken);
                return look.IsSuccess ? Results.Ok(look.Value) : InventoryProblems.Failure(look.Error!);
            })
            .LimitBody(OpeningFileReader.MaxBytes, InventoryProblems.Failure)
            .RequirePermission(InventoryPermissions.Opening)
            .ScopeRefused()
            .WithSummary("Says what the columns of an opening stock file would be, and saves nothing")
            .WithDescription("The body is the file itself, as for the check. `columns` lists each column with its number, header, up to three `samples`, the `field` it would be and what is wrong with it (`unknown`, `ambiguous`, `repeated`, `unnamed`, or `suggested` for a field that has to be confirmed by sending it); `fields` lists what a file may carry and what is `needed`: the warehouse is not when `warehouseId` is sent with the check and the load. Without inventory.cost.read the cost column and a column that is no field have no samples. `headerRow` is the row the column names are in, `firstRows` the first ten rows to pick another from, `totals` the rows that look like totals, and `remembered` is true when a column is as it was chosen for an earlier file. " + Choice + "`language` is en, az, uk or pl (en for anything else) for the labels.");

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
