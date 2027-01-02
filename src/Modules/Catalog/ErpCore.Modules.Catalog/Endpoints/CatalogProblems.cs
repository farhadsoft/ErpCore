using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Http;

namespace ErpCore.Modules.Catalog.Endpoints;

/// <summary>
/// The catalog's RFC 7807 mapping: a missing product, barcode, price or VAT rate is a 404; a code another row already owns, and a VAT
/// setting the company's current settings forbid (the default switched off, the last offered rate switched off, a non-payer's
/// default moved, a concurrent first write),
/// is a 409, as are a code rule changed since it was read and a code series with no free code; a default rate that is not offered and a
/// code rule with a bad value or switched off are a 422; everything else is the caller's input (400). The code travels in the
/// <c>code</c> extension so the SPA can react to it.
/// </summary>
internal static class CatalogProblems
{
    public static IResult Failure(Error error)
    {
        var status = error.Code switch
        {
            "catalog.not_found" or "catalog.price_not_found" or "catalog.vat_rate_unknown"
                or "catalog.group_not_found" or "catalog.price_setting.not_found" or "catalog.characteristic_not_found" => StatusCodes.Status404NotFound,
            "catalog.barcode_taken" or "catalog.code_taken" or "catalog.article_taken" or "catalog.article_doubles" or "catalog.price_list_name_taken"
                or "catalog.vat_default_in_use" or "catalog.vat_last_rate" or "catalog.vat_rate_conflict" or "catalog.vat_not_payer"
                or "catalog.write_contended" or "catalog.group_not_empty" or "catalog.group_stale"
                or "catalog.characteristic_value_taken" or "catalog.characteristic_stale" or "catalog.characteristic_in_stock"
                or "catalog.tracking_in_stock" or "catalog.tracking_on_orders" or "inventory.characteristics_off"
                or "catalog.price_setting.not_draft" or "catalog.price_setting.not_posted"
                or "catalog.price_setting.price_changed_later" or "catalog.price_setting.already_set" or "catalog.price_setting.in_use" or "numbering.format_stale" or "catalog.code_series_exhausted"
                or "metadata.import_running" or "metadata.import_busy" => StatusCodes.Status409Conflict,
            "catalog.vat_default_must_be_enabled" or "catalog.price_setting.invalid" or "catalog.price_date_past" or "catalog.group_cycle" or "catalog.group_too_deep"
                or "catalog.characteristics_not_tracked" or "catalog.kind_tracks_characteristic" or "catalog.price_file.no_prices" or "catalog.price_file.too_large" or "metadata.import_rows_invalid"
                or "numbering.prefix_invalid" or "numbering.digits_invalid" or "numbering.start_invalid" or "numbering.code_series_disabled"
                => StatusCodes.Status422UnprocessableEntity,
            "catalog.price_setting.cost_forbidden" => StatusCodes.Status403Forbidden,
            "metadata.import_type_unsupported" => StatusCodes.Status415UnsupportedMediaType,
            "numbering.series_not_found" or "numbering.year_invalid" or "numbering.series_code_invalid"
                => StatusCodes.Status422UnprocessableEntity,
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
