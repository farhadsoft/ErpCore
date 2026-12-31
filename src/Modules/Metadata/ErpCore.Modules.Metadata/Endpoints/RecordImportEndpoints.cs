using System.Security.Claims;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Export;
using ErpCore.Infrastructure.Http;
using ErpCore.Infrastructure.Import;
using ErpCore.Modules.Metadata.Application;
using ErpCore.Modules.Metadata.Application.Import;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Metadata.Endpoints;

/// <summary>
/// Products and customers from a file: the template to fill in, and one route that checks a file and, with <c>apply=true</c>, loads
/// it. Both need the entity's read and write permission: the answer says which records the company already has. Any other entity is not
/// found, before any permission is asked.
/// </summary>
internal static class RecordImportEndpoints
{
    /// <summary>How a person's matching is sent with a file.</summary>
    private const string Choice =
        "`columns=1:code,2:name,5:-` says which field a column is, by its number, and with `-` that it is not loaded; a column that is not in the list is read by its header. `word=unit:C62:pcs`, repeated for up to 50 words, says which value a word of a choice means. Anything else there is 400 metadata.import_choice_invalid. ";

    public static RouteGroupBuilder MapRecordImports(this RouteGroupBuilder group)
    {
        group.MapGet("/records/{entity}/import/template", async (
                string entity,
                string? language,
                RecordService records,
                ImportTemplateService templates,
                IAuthorizationService authorization,
                ClaimsPrincipal user,
                CancellationToken cancellationToken) =>
            {
                if (ImportProfile.Find(entity) is not { } profile)
                {
                    return NotFound(entity);
                }

                if (await RefusalAsync(entity, records, authorization, user) is { } refusal)
                {
                    return refusal;
                }

                var file = await templates.WriteAsync(profile, language, cancellationToken);
                return file.IsSuccess ? ExportWriter.File(file.Value) : MetadataProblems.Failure(file.Error!);
            })
            .RequireAuthorization()
            .WithSummary("Downloads the workbook to fill in for an import")
            .WithDescription("An XLSX with one column per field a file may carry, the company's own fields included, and a sheet that explains them. `entity` is product or customer; `language` is en, az, uk or pl (en for anything else). Needs the entity's read and write permission.");

        group.MapPost("/records/{entity}/import", async (
                string entity,
                bool? apply,
                string? columns,
                [FromQuery] string[] word,
                HttpRequest request,
                RecordService records,
                RecordImportService imports,
                IAuthorizationService authorization,
                ClaimsPrincipal user,
                CancellationToken cancellationToken) =>
            {
                if (ImportProfile.Find(entity) is not { } profile)
                {
                    return NotFound(entity);
                }

                if (await RefusalAsync(entity, records, authorization, user) is { } refusal)
                {
                    return refusal;
                }

                var choice = ImportChoice.Parse(columns, word);
                if (choice.IsFailure)
                {
                    return MetadataProblems.Failure(choice.Error!);
                }

                if (ImportUpload.IsCsv(request.ContentType) is not { } isCsv)
                {
                    return MetadataProblems.Failure(ImportUpload.TypeUnsupported);
                }

                if (await ImportUpload.ReadAsync(request.Body, ImportProfile.MaxBytes, cancellationToken) is not { } content)
                {
                    return MetadataProblems.Failure(RequestBodyLimit.Refused(ImportProfile.MaxBytes));
                }

                var report = await imports.RunAsync(profile, content, isCsv, apply == true, choice.Value, cancellationToken);
                return report.IsSuccess
                    ? Results.Ok(new
                    {
                        applied = report.Value.Applied,
                        counts = report.Value.Counts,
                        rows = report.Value.Rows,
                        newGroups = report.Value.NewGroups,
                    })
                    : MetadataProblems.Failure(report.Error!);
            })
            .LimitBody(ImportProfile.MaxBytes, MetadataProblems.Failure)
            .RequireAuthorization()
            .WithSummary("Checks a file of records and, with apply=true, loads it")
            .WithDescription("The body is the file itself, XLSX or CSV (UTF-8), at most 2 MB and 2000 rows. Without `apply` nothing is saved: the answer lists every row as new, existing or invalid. With `apply=true` the file is checked again; any invalid row is 422 metadata.import_rows_invalid and nothing is saved, otherwise every row is created, skipped (the company has it) or failed. An existing record is never changed. A product file may name each product's group as a path of names split by \" / \"; `newGroups` lists the groups the company does not have, which a check only names and a load creates. " + Choice + "`entity` is product or customer. Needs the entity's read and write permission.");

        group.MapPost("/records/{entity}/import/columns", async (
                string entity,
                string? language,
                string? columns,
                [FromQuery] string[] word,
                HttpRequest request,
                RecordService records,
                RecordImportService imports,
                IAuthorizationService authorization,
                ClaimsPrincipal user,
                CancellationToken cancellationToken) =>
            {
                if (ImportProfile.Find(entity) is not { } profile)
                {
                    return NotFound(entity);
                }

                if (await RefusalAsync(entity, records, authorization, user) is { } refusal)
                {
                    return refusal;
                }

                var choice = ImportChoice.Parse(columns, word);
                if (choice.IsFailure)
                {
                    return MetadataProblems.Failure(choice.Error!);
                }

                if (ImportUpload.IsCsv(request.ContentType) is not { } isCsv)
                {
                    return MetadataProblems.Failure(ImportUpload.TypeUnsupported);
                }

                if (await ImportUpload.ReadAsync(request.Body, ImportProfile.MaxBytes, cancellationToken) is not { } content)
                {
                    return MetadataProblems.Failure(RequestBodyLimit.Refused(ImportProfile.MaxBytes));
                }

                var look = await imports.LookAsync(profile, content, isCsv, language, choice.Value, cancellationToken);
                return look.IsSuccess ? Results.Ok(look.Value) : MetadataProblems.Failure(look.Error!);
            })
            .LimitBody(ImportProfile.MaxBytes, MetadataProblems.Failure)
            .RequireAuthorization()
            .WithSummary("Says what the columns of a file would be, and saves nothing")
            .WithDescription("The body is the file itself, as for the check. `columns` lists each column with its number, header, up to three `samples`, the `field` it would be, what is wrong with it (`unknown`, `ambiguous`, `unsupported`, `repeated`, `unnamed`) and `elsewhere`, the other loads that take such a column (`prices`, `openingStock`, `debts`). `fields` lists what a file may carry, whether each is `needed`, and the `options` of a choice. `words` lists the words found in a choice's column with the `value` each means, null when nothing says so: at most 50 of `wordCount`, the unexplained ones first. " + Choice + "`language` is en, az, uk or pl (en for anything else) for the labels. `entity` is product or customer. Needs the entity's read and write permission.");

        return group;
    }

    private static IResult NotFound(string entity) => MetadataProblems.Failure(EffectiveDefinitions.NotFound(entity).Error!);

    /// <summary>The 403 of a caller who lacks one of the two permissions; null when they hold both.</summary>
    private static async Task<IResult?> RefusalAsync(
        string entity,
        RecordService records,
        IAuthorizationService authorization,
        ClaimsPrincipal user)
    {
        foreach (var write in new[] { false, true })
        {
            var permission = records.PermissionFor(entity, write);
            if (!await authorization.HasPermissionAsync(user, permission))
            {
                return MetadataProblems.Forbidden(permission);
            }
        }

        return null;
    }
}
