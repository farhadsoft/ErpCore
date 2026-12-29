using System.Text.Json.Nodes;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Http;

namespace ErpCore.Modules.Metadata.Endpoints;

/// <summary>
/// The one place that turns a metadata <see cref="Error"/> into an RFC 7807 problem: a missing entity, record or version is a 404, a
/// write that lost against another writer is a 409, and everything else is the caller's mistake (400). The code travels in the
/// <c>code</c> extension so the SPA can react to it.
/// </summary>
internal static class MetadataProblems
{
    public static IResult Failure(Error error)
    {
        var status = error.Code switch
        {
            "metadata.entity_not_found" or "metadata.version_not_found" or "metadata.record_not_found" =>
                StatusCodes.Status404NotFound,
            "metadata.overlay_stale" or "metadata.record_stale" => StatusCodes.Status409Conflict,
            "parties.tax_id_taken" or "catalog.code_taken" or "catalog.article_taken" => StatusCodes.Status409Conflict,
            "parties.tax_id_taken_customer" or "parties.tax_id_taken_inactive_customer" => StatusCodes.Status409Conflict,
            "parties.tax_id_taken_supplier" or "parties.tax_id_taken_inactive_supplier" => StatusCodes.Status409Conflict,
            "catalog.code_series_exhausted" or "numbering.series_busy" => StatusCodes.Status409Conflict,
            "metadata.import_running" or "metadata.import_busy" => StatusCodes.Status409Conflict,
            "metadata.import_type_unsupported" => StatusCodes.Status415UnsupportedMediaType,
            "metadata.import_rows_invalid" or "numbering.code_series_disabled" => StatusCodes.Status422UnprocessableEntity,
            "metadata.import_stopped" => StatusCodes.Status500InternalServerError,
            "metadata.forbidden" => StatusCodes.Status403Forbidden,
            _ => StatusCodes.Status400BadRequest,
        };

        var extensions = new Dictionary<string, object?>();
        foreach (var (key, value) in error.Extensions ?? new Dictionary<string, object?>())
        {
            extensions[key] = value;
        }

        extensions["code"] = error.Code;
        if (error.Fields is { Count: > 0 } fields)
        {
            extensions["errors"] = fields;
        }

        return Results.Problem(statusCode: status, title: error.Message, extensions: extensions);
    }

    /// <summary>
    /// A caller without <paramref name="permission"/>: a 403 with a code, so the page can word it in the app language. The
    /// missing permission travels in the <c>permission</c> extension for API callers; the page does not show it.
    /// </summary>
    public static IResult Forbidden(string permission) =>
        Failure(new Error(
            "metadata.forbidden",
            $"You do not have the permission '{permission}'.",
            Extensions: new Dictionary<string, object?> { ["permission"] = permission }));
}
