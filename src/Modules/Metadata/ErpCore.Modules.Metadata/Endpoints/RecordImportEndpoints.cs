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
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Metadata.Endpoints;

/// <summary>
/// Products and customers from a file: the template to fill in, and one route that checks a file and, with <c>apply=true</c>, loads
/// it. Both need the entity's read and write permission: the answer says which records the company already has. Any other entity is not
/// found, before any permission is asked.
/// </summary>
internal static class RecordImportEndpoints
{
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

                if (ImportUpload.IsCsv(request.ContentType) is not { } isCsv)
                {
                    return MetadataProblems.Failure(ImportUpload.TypeUnsupported);
                }

                if (await ImportUpload.ReadAsync(request.Body, ImportProfile.MaxBytes, cancellationToken) is not { } content)
                {
                    return MetadataProblems.Failure(RequestBodyLimit.Refused(ImportProfile.MaxBytes));
                }

                var report = await imports.RunAsync(profile, content, isCsv, apply == true, cancellationToken);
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
            .WithDescription("The body is the file itself, XLSX or CSV (UTF-8), at most 2 MB and 2000 rows. Without `apply` nothing is saved: the answer lists every row as new, existing or invalid. With `apply=true` the file is checked again; any invalid row is 422 metadata.import_rows_invalid and nothing is saved, otherwise every row is created, skipped (the company has it) or failed. An existing record is never changed. A product file may name each product's group as a path of names split by \" / \"; `newGroups` lists the groups the company does not have, which a check only names and a load creates. `entity` is product or customer. Needs the entity's read and write permission.");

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
