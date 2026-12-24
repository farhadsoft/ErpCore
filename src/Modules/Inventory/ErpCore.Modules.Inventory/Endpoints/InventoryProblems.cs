using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Http;

namespace ErpCore.Modules.Inventory.Endpoints;

/// <summary>
/// Inventory's RFC 7807 mapping: a missing warehouse or count is a 404; an already posted document, a taken warehouse code, a
/// refused issue, a warehouse or a code rule changed since it was read, a code series that is busy or has no free code and a write that lost a race are
/// 409; a source key reserved for sales documents and a code rule with a bad value or switched off are a 422; everything else is the
/// caller's input (400). The code travels in the <c>code</c> extension.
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
                or "identity.employee_inactive" or "inventory.insufficient_stock" or "inventory.counted_since" or "inventory.warehouse_stale"
                or "inventory.write_contended"
                or "inventory.opening_stock_moved" or "inventory.opening_chart_unready"
                or "inventory.opening_cancel_moved" or "inventory.cancel_already_cancelled" or "inventory.cancel_not_opening"
                or "numbering.format_stale" or "numbering.series_busy" or "catalog.code_series_exhausted"
                => StatusCodes.Status409Conflict,
            "inventory.source_key_reserved" or "numbering.prefix_invalid" or "numbering.digits_invalid" or "numbering.start_invalid"
                or "numbering.code_series_disabled" => StatusCodes.Status422UnprocessableEntity,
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
