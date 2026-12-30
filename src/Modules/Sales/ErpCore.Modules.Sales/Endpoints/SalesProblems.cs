using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Http;

namespace ErpCore.Modules.Sales.Endpoints;

/// <summary>
/// Sales' RFC 7807 mapping: a posted or invoiced document refuses a second change with 409, a stock refusal is 409 too (the
/// document is fine, the stock is not), a missing document is 404 and everything else is the caller's input (400). The code travels
/// in the <c>code</c> extension so the SPA can react to it.
/// </summary>
internal static class SalesProblems
{
    public static IResult Failure(Error error)
    {
        var status = error.Code switch
        {
            "access.out_of_scope" => StatusCodes.Status403Forbidden,
            "sales.order_not_found" or "sales.invoice_not_found" or "sales.price_list_not_found"
                or "inventory.characteristic_not_found" or "inventory.warehouse_not_found"
                or "inventory.product_not_found" => StatusCodes.Status404NotFound,
            "sales.document_integrity" => StatusCodes.Status500InternalServerError,
            "sales.invoice_posted"
                or "sales.credit_note_fixed"
                or "sales.order_invoiced"
                or "sales.stale_version"
                or "sales.write_contended"
                or "sales.order_already_invoiced"
                or "sales.order_has_documents"
                or "sales.order_marked"
                or "sales.order_money_recorded"
                or "sales.order_money_held"
                or "sales.order_advance_customer_mismatch"
                or "sales.order_advance_other_shop"
                or "sales.order_quantity_exceeded"
                or "sales.today_price_not_lower"
                or "sales.order_no_warehouse"
                or "sales.order_nothing_left"
                or "inventory.write_contended"
                or "numbering.series_busy"
                or "sales.order_invoice_customer_fixed"
                or "sales.document_marked"
                or "sales.credit_stale"
                or "sales.credit_zero"
                or "sales.invoice_not_posted"
                or "inventory.insufficient_stock"
                or "inventory.sold_before_count"
                or "inventory.sold_before_opening"
                or "inventory.short_on_date"
                or "inventory.already_posted"
                or "inventory.characteristics_off"
                or "inventory.characteristic_inactive"
                or "sales.exemption_basis_missing"
                or "sales.issue_date_out_of_order"
                or "sales.issue_date_before_last"
                or "sales.credit_note_date_before_last"
                or "sales.sale_date_out_of_range"
                or "sales.seller_tax_id_missing"
                or "sales.base_currency_invalid"
                or "sales.price_list_currency"
                or "sales.price_below_minimum"
                or "sales.price_not_in_list"
                or "sales.price_date_not_allowed"
                or "sales.price_change_not_allowed"
                or "sales.discount_change_not_allowed"
                or "sales.price_list_missing"
                or "sales.price_list_change_not_allowed"
                or "sales.date_not_today"
                or "identity.employee_inactive"
                or "sales.vat_status_changed"
                or "sales.payment_not_allowed_on_posted"
                or "sales.invoice_customer_off"
                or "sales.retail_buyer_other_shop"
                or "sales.retail_buyer_not_offered"
                or "sales.retail_buyer_full_payment_required"
                or "sales.retail_payment_must_equal_total"
                or "sales.retail_nothing_to_pay"
                or "sales.print_form_not_allowed" => StatusCodes.Status409Conflict,
            "sales.credit_required" or "sales.credit_price_required" or "sales.payment_right_required" => StatusCodes.Status403Forbidden,
            "sales.sender_unconfirmed" or "sales.owner_unconfirmed" => StatusCodes.Status403Forbidden,
            "sales.send_rate_limited" or "sales.print_rate_limited" or "sales.print_busy" => StatusCodes.Status429TooManyRequests,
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
