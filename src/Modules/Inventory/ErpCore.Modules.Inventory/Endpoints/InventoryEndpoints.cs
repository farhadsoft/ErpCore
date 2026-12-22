using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Modules.Inventory.Infrastructure;
using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Inventory.Endpoints;

/// <summary>
/// The inventory routes: warehouses, the three posting kinds, the balance of one product, the movement list, the company settings and
/// stock counts. A posting is one document; a transfer records its two movements and one event each.
/// </summary>
internal static class InventoryEndpoints
{
    public static RouteGroupBuilder MapInventory(this RouteGroupBuilder group)
    {
        group.MapGet("/warehouses", async (IInventoryService inventory, CancellationToken cancellationToken) =>
            {
                var result = await inventory.ListWarehousesAsync(cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Read)
            .WithSummary("Lists the warehouses of the company");

        group.MapPost("/warehouses", async (
                WarehouseInput input,
                IInventoryService inventory,
                CancellationToken cancellationToken) =>
            {
                var result = await inventory.CreateWarehouseAsync(input, cancellationToken);
                return result.IsSuccess
                    ? Results.Created($"/api/inventory/warehouses/{result.Value.Id}", result.Value)
                    : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Write)
            .WithSummary("Creates a warehouse");

        group.MapPut("/warehouses/{id:guid}", async (
                Guid id,
                WarehouseInput input,
                IInventoryService inventory,
                CancellationToken cancellationToken) =>
            {
                var result = await inventory.UpdateWarehouseAsync(id, input, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Write)
            .WithSummary("Changes a warehouse")
            .WithDescription("A warehouse is deactivated with isActive:false, never deleted.");

        MapPosting(group, "/receipts", StockMovementKinds.Receipt, "Receives stock at a unit cost");
        MapPosting(group, "/issues", StockMovementKinds.Issue, "Issues stock at the moving average cost");
        MapPosting(group, "/transfers", StockMovementKinds.Transfer, "Moves stock between two warehouses at the issue's cost");

        group.MapGet("/balances", async (
                Guid warehouseId,
                Guid productId,
                IStockQuery stock,
                CancellationToken cancellationToken) =>
            {
                var balance = await stock.GetBalanceAsync(warehouseId, productId, cancellationToken);
                return Results.Ok(InventoryWire.Balance(balance));
            })
            .RequirePermission(InventoryPermissions.Read)
            .WithSummary("The quantity and average cost of one product in one warehouse")
            .WithDescription("Amounts are decimal strings in the response body, never JSON numbers.");

        group.MapGet("/movements", async (
                Guid? productId,
                Guid? warehouseId,
                int? limit,
                Guid? cursor,
                DateOnly? from,
                DateOnly? to,
                string? sourceType,
                Guid? sourceId,
                IInventoryService inventory,
                CancellationToken cancellationToken) =>
            {
                var sourceKey = SourceKey(sourceType, sourceId);
                if (sourceKey.IsFailure)
                {
                    return InventoryProblems.Failure(sourceKey.Error!);
                }

                var result = await inventory.ListMovementsAsync(
                    new MovementFilter(productId, warehouseId, limit, cursor, from, to, sourceKey.Value),
                    cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(new
                    {
                        items = result.Value.Items.Select(movement => InventoryWire.Movement(
                            movement,
                            result.Value.WarehouseNames?.GetValueOrDefault(movement.WarehouseId))),
                        nextCursor = result.Value.NextCursor,
                    })
                    : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Read)
            .WithSummary("Lists stock movements, newest first, in keyset pages")
            .WithDescription("Pass `nextCursor` back as `cursor`; `limit` is 1-200 (50 by default); `from` and `to` (yyyy-MM-dd, inclusive, UTC days) bound when the movement happened. "
                + "`sourceType` (`sales.invoice` or `sales.credit_note`) with `sourceId` lists only the movements that document posted; a draft or a document "
                + "without goods has none.");

        group.MapGet("/settings", async (IInventoryService inventory, CancellationToken cancellationToken) =>
            {
                var result = await inventory.GetSettingsAsync(cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.SettingsManage)
            .WithSummary("The company's inventory settings");

        group.MapPut("/settings", async (
                InventorySettingsInput input,
                IInventoryService inventory,
                CancellationToken cancellationToken) =>
            {
                var result = await inventory.SetSettingsAsync(input, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.SettingsManage)
            .WithSummary("Changes whether stock may go negative");

        group.MapGet("/counts", async (
                string? status,
                Guid? warehouseId,
                DateOnly? from,
                DateOnly? to,
                IInventoryService inventory,
                CancellationToken cancellationToken) =>
            {
                var result = await inventory.ListCountsAsync(new CountFilter(status, warehouseId, from, to), cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(result.Value.Select(InventoryWire.CountSummary))
                    : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Read)
            .WithSummary("The company's stock counts, newest first (at most 500)")
            .WithDescription("Filters: status (draft or posted), warehouseId, and from/to, the UTC day the count was started, inclusive.");

        group.MapGet("/counts/{id:guid}", async (Guid id, IInventoryService inventory, CancellationToken cancellationToken) =>
            {
                var result = await inventory.GetCountAsync(id, cancellationToken);
                return result.IsSuccess ? Results.Ok(InventoryWire.Count(result.Value)) : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Read)
            .WithSummary("One stock count with its lines: counted, expected and their difference")
            .WithDescription("Expected and difference are null until the count is posted; the expected quantity is filled from the balance at posting.");

        group.MapPost("/counts", async (
                CountBody body,
                IInventoryService inventory,
                CancellationToken cancellationToken) =>
            {
                var input = InventoryWire.ToCount(body);
                if (input.IsFailure)
                {
                    return InventoryProblems.Failure(input.Error!);
                }

                var result = await inventory.CreateCountAsync(input.Value, cancellationToken);
                return result.IsSuccess ? CountCreated(result.Value) : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Write)
            .Idempotent<StockCountView>("inventory", CountCreated)
            .WithSummary("Starts a stock count of a warehouse, with its counted lines")
            .WithDescription("A counted quantity is a decimal string, never a JSON number. An Idempotency-Key header makes a retry replay the same draft.");

        group.MapPut("/counts/{id:guid}/lines", async (
                Guid id,
                IReadOnlyList<CountLineBody> body,
                IInventoryService inventory,
                CancellationToken cancellationToken) =>
            {
                var lines = InventoryWire.ToCountLines(body);
                if (lines.IsFailure)
                {
                    return InventoryProblems.Failure(lines.Error!);
                }

                var result = await inventory.SetCountLinesAsync(id, lines.Value, cancellationToken);
                return result.IsSuccess ? Results.Ok(InventoryWire.Count(result.Value)) : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Write)
            .WithSummary("Replaces the counted lines of a draft stock count")
            .WithDescription("A counted quantity is a decimal string, never a JSON number. A posted count refuses a change with inventory.count_posted.");

        group.MapPost("/counts/{id:guid}/post", async (
                Guid id,
                IInventoryService inventory,
                CancellationToken cancellationToken) =>
            {
                var result = await inventory.PostCountAsync(id, cancellationToken);
                return result.IsSuccess ? Results.Ok(InventoryWire.Count(result.Value)) : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Write)
            .WithSummary("Posts the count: one count_adjustment per non-zero difference")
            .WithDescription("The expected quantity is filled from the locked balance at posting.");

        return group;
    }

    /// <summary>
    /// The source filter of the movement list and its export: none, or one sales document named by <c>sourceType</c> and
    /// <c>sourceId</c> together.
    /// </summary>
    internal static Result<string?> SourceKey(string? sourceType, Guid? sourceId)
    {
        if (sourceType is null && sourceId is null)
        {
            return Result.Success<string?>(null);
        }

        var sourceKey = sourceId is { } id && id != Guid.Empty ? MovementSources.KeyFor(sourceType, id) : null;
        return sourceKey is not null
            ? Result.Success<string?>(sourceKey)
            : Result.Failure<string?>(new Error(
                "inventory.request_invalid",
                "sourceType (sales.invoice or sales.credit_note) and sourceId name one document together.",
                new Dictionary<string, IReadOnlyList<string>>
                {
                    [sourceType is null or MovementSources.SalesInvoice or MovementSources.SalesCreditNote ? "sourceId" : "sourceType"] =
                        ["sourceType is sales.invoice or sales.credit_note, with the document's id as sourceId."],
                }));
    }

    /// <summary>A receipt, issue or transfer: the body is a <see cref="StockPosting"/> without its kind, which the route fixes.</summary>
    private static void MapPosting(RouteGroupBuilder group, string path, string kind, string summary) =>
        group.MapPost(path, async (
                StockPostingBody body,
                IStockService stock,
                CancellationToken cancellationToken) =>
            {
                var posting = InventoryWire.ToPosting(body, kind);
                if (posting.IsFailure)
                {
                    return InventoryProblems.Failure(posting.Error!);
                }

                var result = await stock.PostAsync(posting.Value, transaction: null, cancellationToken);
                return result.IsSuccess ? Posted(result.Value) : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Write)
            .Idempotent<StockPostingResult>("inventory", Posted)
            .WithSummary(summary)
            .WithDescription("The body is { warehouseId, targetWarehouseId, lines: [{ productId, quantity, unitCost }], sourceKey }; quantity and unitCost are decimal strings, never JSON numbers. Posting the same sourceKey twice is inventory.already_posted; one that starts with sales: is reserved and answers 422 inventory.source_key_reserved.");

    /// <summary>The answer to a new count; creating it records exactly this into its key row, inside its own transaction.</summary>
    private static IResult CountCreated(StockCountView count) =>
        Results.Created($"/api/inventory/counts/{count.Id}", InventoryWire.Count(count));

    /// <summary>The answer to a posting; the posting records exactly this into its key row, inside its own transaction.</summary>
    private static IResult Posted(StockPostingResult posted) =>
        Results.Created("/api/inventory/movements", InventoryWire.Posting(posted));
}
