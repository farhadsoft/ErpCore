using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Http;

namespace ErpCore.Modules.Parties.Endpoints;

/// <summary>
/// Parties' RFC 7807 mapping: a missing party or child row is a 404, a tax ID another party already owns is a 409 (and names that
/// party), a concurrent edit or a non-empty group is a 409, a cycle or a sixth level
/// of the counterparty tree is a 422, and everything else is the caller's input (400). The code travels in the <c>code</c>
/// extension so the SPA can react to it.
/// </summary>
internal static class PartiesProblems
{
    public static IResult Failure(Error error)
    {
        var status = error.Code switch
        {
            "parties.not_found" or "parties.group_not_found" => StatusCodes.Status404NotFound,
            "parties.tax_id_taken" or "parties.stale" or "parties.write_contended"
                or "parties.group_not_empty" or "parties.group_stale" => StatusCodes.Status409Conflict,
            "parties.group_cycle" or "parties.group_too_deep" => StatusCodes.Status422UnprocessableEntity,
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
}
