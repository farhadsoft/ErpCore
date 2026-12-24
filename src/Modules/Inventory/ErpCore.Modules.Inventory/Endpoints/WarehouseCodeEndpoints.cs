using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Numbering.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Inventory.Endpoints;

/// <summary>The company's rule for warehouse codes (GH #771): read it, change it and see the next code.</summary>
internal static class WarehouseCodeEndpoints
{
    /// <summary>The rule is six short values; the body is read before they can be checked.</summary>
    private const long BodyLimit = 4_096;

    public static RouteGroupBuilder MapWarehouseCodes(this RouteGroupBuilder group)
    {
        group.MapGet("/settings/warehouse-code", async (IWarehouseCodes codes, CancellationToken cancellationToken) =>
            {
                var result = await codes.GetAsync(cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Read)
            .ScopeRefused()
            .WithSummary("How the codes of new warehouses look")
            .WithDescription("Answers { prefix, digits, yearPart, startValue, enabled, version }. A company that saved no rule has the built-in one, A-001 and up, with version 0.");

        group.MapPut("/settings/warehouse-code", async (
                SeriesFormatInput input,
                IWarehouseCodes codes,
                CancellationToken cancellationToken) =>
            {
                var result = await codes.SetAsync(input, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : InventoryProblems.Failure(result.Error!);
            })
            .WithMetadata(new RequestSizeLimitAttribute(BodyLimit))
            .RequirePermission(InventoryPermissions.SettingsManage)
            .ScopeRefused()
            .WithSummary("Changes how the codes of new warehouses look")
            .WithDescription("Every field is required (400 numbering.format_incomplete); `version` is the one read, 0 for the built-in rule. An old version is 409 numbering.format_stale; a bad prefix, digit count or start number is 422 numbering.prefix_invalid, numbering.digits_invalid or numbering.start_invalid; a body over 4096 bytes is 413. Existing codes stay as they are and the count goes on; raising startValue jumps the count, lowering it never reuses a number.");

        group.MapGet("/settings/warehouse-code/preview", async (IWarehouseCodes codes, CancellationToken cancellationToken) =>
            {
                var result = await codes.PreviewAsync(cancellationToken);
                return result.IsSuccess ? Results.Ok(new { next = result.Value }) : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Read)
            .ScopeRefused()
            .WithSummary("The next warehouse code by the company's rule")
            .WithDescription("Answers { next }. It reserves nothing: two people can see the same code. A rule that is off is 422 numbering.code_series_disabled; when the next codes are all taken it is 409 catalog.code_series_exhausted.");

        return group;
    }
}
