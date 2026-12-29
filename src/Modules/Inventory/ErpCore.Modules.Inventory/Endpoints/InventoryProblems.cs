using ErpCore.Infrastructure.Authorization;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Http;

namespace ErpCore.Modules.Inventory.Endpoints;

/// <summary>
/// Inventory's RFC 7807 mapping: a missing warehouse or count is a 404; an already posted document, a taken warehouse code, a
/// refused issue, a warehouse or a code rule changed since it was read, a code series that is busy or has no free code and a write that lost a race are
/// 409; a source key reserved for sales documents and a code rule with a bad value or switched off are a 422; everything else is the
/// caller's input (400), and a write into a location outside the member's own is 403. An opening stock file answers as a file of records does: 409 while another one is loaded or read, 415, 422 for its rows, 500. The code travels in the <c>code</c> extension.
/// </summary>
internal static class InventoryProblems
{
    public static IResult Failure(Error error)
    {
        var status = error.Code switch
        {
            DataScopeMiddleware.OutOfScopeCode => StatusCodes.Status403Forbidden,
            "inventory.not_found" or "inventory.warehouse_not_found" or "inventory.product_not_found" or "inventory.state_not_found"
                or "inventory.characteristic_not_found" =>
                StatusCodes.Status404NotFound,
            "inventory.already_posted" or "inventory.count_posted" or "inventory.warehouse_code_taken" or "inventory.date_not_today"
                or "identity.employee_inactive" or "inventory.supplier_inactive" or "inventory.insufficient_stock" or "inventory.counted_since" or "inventory.opened_since" or "inventory.sold_before_count"
                or "inventory.sold_before_opening" or "inventory.short_on_date" or "inventory.count_moved" or "inventory.count_stale" or "inventory.warehouse_stale"
                or "inventory.draft_stale" or "inventory.draft_posted" or "inventory.draft_marked"
                or "inventory.write_contended"
                or "inventory.opening_stock_moved" or "inventory.opening_stock_not_received" or "inventory.opening_chart_unready"
                or "inventory.opening_cancel_moved" or "inventory.cancel_already_cancelled" or "inventory.cancel_not_opening"
                or "inventory.cancel_not_receipt" or "inventory.cancel_not_enough_stock" or "inventory.cancel_counted_after"
                or "inventory.cancel_entry_reversed" or "inventory.cancel_paid" or "inventory.cancel_no_value"
                or "inventory.cancel_period_closed" or "inventory.cancel_debt_unknown"
                or "numbering.format_stale" or "numbering.series_busy" or "catalog.code_series_exhausted"
                or "metadata.import_running" or "metadata.import_busy"
                or "inventory.state_name_taken" or "inventory.state_new_fixed" or "inventory.state_stale"
                or "inventory.transfer_needs_document" or "inventory.transfer_not_on_the_way" or "inventory.transfer_closed"
                or "inventory.transfer_more_than_open" or "inventory.warehouse_has_open_transfers"
                or "inventory.states_off" or "inventory.state_in_use"
                or "inventory.characteristics_off" or "inventory.characteristic_inactive"
                or "inventory.characteristics_in_stock" or "inventory.characteristics_on_orders"
                or "catalog.characteristic_inactive" or "catalog.characteristic_stale"
                => StatusCodes.Status409Conflict,
            "inventory.source_key_reserved" or "numbering.prefix_invalid" or "numbering.digits_invalid" or "numbering.start_invalid"
                or "numbering.code_series_disabled" or "metadata.import_rows_invalid" => StatusCodes.Status422UnprocessableEntity,
            "metadata.import_type_unsupported" => StatusCodes.Status415UnsupportedMediaType,
            "metadata.import_stopped" => StatusCodes.Status500InternalServerError,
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
