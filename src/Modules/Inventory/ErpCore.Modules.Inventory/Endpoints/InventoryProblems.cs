using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Http;

namespace ErpCore.Modules.Inventory.Endpoints;

/// <summary>
/// Inventory's RFC 7807 mapping: a missing warehouse or count is a 404; an already posted document, a taken warehouse code, a
/// refused issue, a warehouse changed since it was read and a write that lost a race are 409; a source key reserved for sales documents is a 422; everything else is the caller's input (400). The code travels in the <c>code</c> extension.
/// </summary>
internal static class InventoryProblems
{
    public static IResult Failure(Error error)
    {
        var status = error.Code switch
        {
            "inventory.not_found" or "inventory.warehouse_not_found" or "inventory.product_not_found" =>
                StatusCodes.Status404NotFound,
            "inventory.already_posted" or "inventory.count_posted" or "inventory.warehouse_code_taken"
                or "inventory.insufficient_stock" or "inventory.warehouse_stale" or "inventory.write_contended"
                => StatusCodes.Status409Conflict,
            "inventory.source_key_reserved" => StatusCodes.Status422UnprocessableEntity,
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
