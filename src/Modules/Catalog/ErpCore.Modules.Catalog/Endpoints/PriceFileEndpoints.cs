using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Export;
using ErpCore.Infrastructure.HeavyReads;
using ErpCore.Infrastructure.Http;
using ErpCore.Infrastructure.Import;
using ErpCore.Modules.Audit.Contracts;
using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Reporting.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Catalog.Endpoints;

/// <summary>Today's prices as a file, and a file of new prices as one draft price document (ERPCO-642).</summary>
internal static class PriceFileEndpoints
{
    /// <summary>How a person's matching is sent with a file.</summary>
    private const string Choice =
        "`columns=1:Kod,2:Ad,6:<price type id>,7:-` says which field a column is, by its number, and with `-` that it is not loaded; a column that is not in the list is read by its header. `headerRow=3` says which of the first ten rows holds the column names (without it they are looked for there; the rows above are never loaded). A row that only adds up the others, such as `Cəmi`, is not loaded unless `keepTotals=true`. Anything else there is 400 metadata.import_choice_invalid. What is chosen here is remembered for the company once every column is settled, so the next file of this kind with the same column names needs no choice; a choice that is sent always wins. ";

    public static RouteGroupBuilder MapPriceFile(this RouteGroupBuilder group)
    {
        group.MapGet("/price-setting/file", async (
                string? format,
                string? csv,
                IPriceFileService prices,
                IAuditTrail audit,
                CancellationToken cancellationToken) =>
            {
                var file = await prices.DownloadAsync(cancellationToken);
                return await ListExport.FileAsync(
                    "catalog.prices", file.Table, file.Table.Rows.Count, format, csv, new { asOf = file.On }, audit.RecordAsync, cancellationToken);
            })
            .HeavyRead()
            .RequirePermission(CatalogPermissions.Read)
            .RequirePermission(ReportingPermissions.Export)
            .WithSummary("Downloads today's prices of every product, the file to fill in with new ones")
            .WithDescription("CSV or XLSX: `Kod`, `Ad` and one column per price type, with the price in force today and an empty cell where there is none. Products marked for deletion are left out, and so is the cost column for a caller without the cost permission.");

        group.MapPost("/price-setting/import", async (
                string? columns,
                string? headerRow,
                string? keepTotals,
                HttpRequest request,
                IPriceFileService prices,
                CancellationToken cancellationToken) =>
            {
                var choice = ImportChoice.Parse(columns, null, headerRow, keepTotals);
                if (choice.IsFailure)
                {
                    return CatalogProblems.Failure(choice.Error!);
                }

                if (ImportUpload.IsCsv(request.ContentType) is not { } isCsv)
                {
                    return CatalogProblems.Failure(ImportUpload.TypeUnsupported);
                }

                if (await ImportUpload.ReadAsync(request.Body, PriceFileReader.MaxBytes, cancellationToken) is not { } content)
                {
                    return CatalogProblems.Failure(RequestBodyLimit.Refused(PriceFileReader.MaxBytes));
                }

                var load = await prices.LoadAsync(content, isCsv, choice.Value, cancellationToken);
                return load.IsSuccess
                    ? Results.Created($"/api/catalog/price-setting/documents/{load.Value.Id}", load.Value)
                    : CatalogProblems.Failure(load.Error!);
            })
            .LimitBody(PriceFileReader.MaxBytes, CatalogProblems.Failure)
            .RequirePermission(CatalogPermissions.Write)
            .WithSummary("Loads a file of prices into one new draft price document")
            .WithDescription("The body is the file itself, XLSX or CSV (UTF-8), at most 2 MB and 5000 rows: `Kod`, an optional `Ad` that is not read, and one column per price type, named as the type is. An empty cell changes nothing and a row without a price is left out. No price changes until the draft is posted. An unknown column is 400 metadata.import_header_invalid; any bad row is 422 metadata.import_rows_invalid with the first 100 of them, each error with `typed`, the start of what the cell holds (left out for a column with no name from a caller without the cost permission); nothing is saved then. " + Choice + "The answer names the draft, `headerRow`, the row the column names were read from, `totals`, the total rows that were not loaded, and `remembered`, true when a column was read as it was chosen for an earlier file. Every call that succeeds makes a new draft.");

        group.MapPost("/price-setting/import/columns", async (
                string? columns,
                string? headerRow,
                string? keepTotals,
                string? language,
                HttpRequest request,
                IPriceFileService prices,
                CancellationToken cancellationToken) =>
            {
                var choice = ImportChoice.Parse(columns, null, headerRow, keepTotals);
                if (choice.IsFailure)
                {
                    return CatalogProblems.Failure(choice.Error!);
                }

                if (ImportUpload.IsCsv(request.ContentType) is not { } isCsv)
                {
                    return CatalogProblems.Failure(ImportUpload.TypeUnsupported);
                }

                if (await ImportUpload.ReadAsync(request.Body, PriceFileReader.MaxBytes, cancellationToken) is not { } content)
                {
                    return CatalogProblems.Failure(RequestBodyLimit.Refused(PriceFileReader.MaxBytes));
                }

                var look = await prices.LookAsync(content, isCsv, language, choice.Value, cancellationToken);
                return look.IsSuccess ? Results.Ok(look.Value) : CatalogProblems.Failure(look.Error!);
            })
            .LimitBody(PriceFileReader.MaxBytes, CatalogProblems.Failure)
            .RequirePermission(CatalogPermissions.Write)
            .WithSummary("Says what the columns of a price file would be, and saves nothing")
            .WithDescription("The body is the file itself, as for the load. `columns` lists each column with its number, header, up to three `samples`, the `field` it would be and what is wrong with it (`unknown`, `ambiguous`, `repeated`, `unnamed`, or `suggested` for a field that has to be confirmed by sending it); `fields` lists what a file may carry: `Kod`, `Ad` and each price type by its id. Without the cost permission the cost list is not named and a column that is no field has no samples. `headerRow` is the row the column names are in, `firstRows` the first ten rows to pick another from, `totals` the rows that look like totals, and `remembered` is true when a column is as it was chosen for an earlier file. " + Choice + "`language` is en, az, uk or pl (en for anything else) for the labels.");

        return group;
    }
}
