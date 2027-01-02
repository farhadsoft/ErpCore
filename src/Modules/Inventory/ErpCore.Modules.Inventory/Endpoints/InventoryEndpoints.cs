using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Http;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Inventory.Infrastructure;
using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Inventory.Endpoints;

/// <summary>
/// The inventory routes: warehouses, the three posting kinds, the documents they made, the balance of one product, the movement list, the company settings and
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
            .ScopeOpen("warehouse names are needed as a transfer destination")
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
            .ScopeRefused()
            .WithSummary("Creates a warehouse")
            .WithDescription("An empty code gets the next code of the company's rule; with the rule off it answers 422 numbering.code_series_disabled.");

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
            .ScopeRefused()
            .WithSummary("Changes a warehouse")
            .WithDescription("A warehouse is deactivated with isActive:false, never deleted. `kind` (warehouse or shop) only labels it; left out, it stays as it is.");

        group.MapGet("/warehouses/{id:guid}/open-transfers", async (
                Guid id,
                Guid[] productId,
                IInventoryService inventory,
                CancellationToken cancellationToken) =>
            {
                if (productId.Length > StockQuantityView.MaxProducts)
                {
                    return InventoryProblems.Failure(new Error(
                        "inventory.stock_too_many_products",
                        $"Ask for at most {StockQuantityView.MaxProducts} products at a time."));
                }

                var rows = await inventory.OpenTransfersAsync(id, productId, cancellationToken);
                return Results.Ok(rows.Select(InventoryWire.OpenTransfer));
            })
            .RequirePermission(InventoryPermissions.Read)
            .ScopeFiltered()
            .WithSummary("The goods on the way to and from one warehouse, per transfer and product")
            .WithDescription("For whoever counts the warehouse: these goods are in no warehouse's quantity. `direction` is to_warehouse (coming here) or from_warehouse (sent from here), `otherWarehouseId` is the other end, `quantity` is what is still on the way and `goingBack` the part of it the receiving side sent back. "
                + "Repeat `productId` to keep to some products (at most 100); without one, all are listed. A member limited to locations sees the transfers that touch their own. No cost is in the answer. The answer to a count posting carries the same rows for the counted products.");

        MapPosting(group, "/receipts", StockMovementKinds.Receipt, "Receives stock at a unit cost");
        MapPosting(group, "/issues", StockMovementKinds.Issue, "Issues stock at the moving average cost");
        MapPosting(group, "/transfers", StockMovementKinds.Transfer, "Moves stock between two warehouses at the issue's cost");

        group.MapPost("/opening-stock", async (
                OpeningStockBody body,
                IStockDocumentService documents,
                CancellationToken cancellationToken) =>
            {
                var posting = InventoryWire.ToPosting(
                    new StockPostingBody(body.WarehouseId, TargetWarehouseId: null, body.Lines, body.SourceKey),
                    StockMovementKinds.Opening);
                if (posting.IsFailure)
                {
                    return InventoryProblems.Failure(posting.Error!);
                }

                var result = await documents.PostOpeningAsync(
                    posting.Value, body.AsOf, body.EmployeeId, InventoryWire.Typed(body.Lines), cancellationToken);
                return result.IsSuccess ? Posted(result.Value) : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Opening)
            .ScopeRefused()
            .Idempotent<StockDocumentView>("inventory", Posted)
            .WithSummary("Enters the stock the company already had, as of a chosen date")
            .WithDescription("The body is { warehouseId, asOf, lines: [{ productId, quantity, unitCost }], sourceKey }; asOf is yyyy-MM-dd, from 2000-01-01 to today in the company's time zone; quantity and unitCost (excluding VAT, base currency) are decimal strings greater than zero with at most four decimal places, and a product is listed once, or once per value of its characteristic. "
                + "In a company that uses characteristics a line of a product that tracks one names it (inventory.characteristic_required): characteristicId, or characteristic with the text, which adds a value the product does not have. "
                + "The document is dated asOf and numbered IQ in the year it is posted. It is refused for a product with any movement in the warehouse (inventory.opening_stock_moved, every such line named), for a product with a piece sent to the warehouse before the date and not taken in before it (inventory.opening_stock_not_received, every such line named), for a company outside Azerbaijan and Ukraine (inventory.opening_country_unsupported) and when the chart of accounts cannot take the entry (inventory.opening_chart_unready).");

        group.MapPost("/opening-stock/{id:guid}/cancel", async (
                Guid id,
                IStockDocumentService documents,
                CancellationToken cancellationToken,
                [FromBody] OpeningCancelBody? body = null) =>
            {
                var result = await documents.CancelOpeningAsync(id, body?.EmployeeId, cancellationToken);
                return result.IsSuccess ? Cancelled(result.Value) : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Opening)
            .ScopeRefused()
            .Idempotent<StockDocumentDetail>("inventory", Cancelled)
            .BodyMayBeMissing()
            .WithSummary("Cancels an opening stock document by reversal movements")
            .WithDescription("The body is optional: { employeeId? } names the employee who cancels, by default the signed-in user's own (identity.employee_unknown, identity.employee_inactive). The stock is taken back by opening_cancel movements dated like the document, and each journal entry is the mirror of the one the opening booked (waiting among the ledger's posting failures while that one is not posted); the document and its number stay, with cancelledAt, cancelledBy and reversalDocumentId set, and the answer is the document with lines and reversalLines. "
                + "It is refused when the document is already cancelled (inventory.cancel_already_cancelled), is not opening stock (inventory.cancel_not_opening), is dated in the company's closed period (identity.period_closed, with closedUntil), or a product of it was moved or counted in the warehouse after the document was posted (inventory.opening_cancel_moved, every such line named); what was recorded before does not stand in the way, and movements of cancelled opening documents do not count. The product keeps the last unit cost it had before the document.");

        group.MapPost("/receipts/{id:guid}/cancel", async (
                Guid id,
                [FromBody] ReceiptCancelBody body,
                IStockDocumentService documents,
                CancellationToken cancellationToken) =>
            {
                var result = await documents.CancelReceiptAsync(id, body.Reason, cancellationToken);
                return result.IsSuccess ? Cancelled(result.Value) : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.ReceiptCancel)
            .ScopeRefused()
            .Idempotent<StockDocumentDetail>("inventory", Cancelled)
            .WithSummary("Cancels a posted goods receipt by reversal movements")
            .WithDescription("The body is { reason } (1 to 500 characters, inventory.request_invalid otherwise); the Idempotency-Key header is optional. The stock is taken back by receipt_cancel movements dated today in the company's time zone, at the value the stock still holds of the receipt (what has been sold since keeps its cost), and the ledger books Dr GRNI (531) the receipt's cost, Cr inventory (205) the value taken out, and the difference to cost of goods sold (701). The document and its number stay, with cancelledAt, cancelledBy, cancelReason and reversalDocumentId set, and the answer is the document with lines and reversalLines. "
                + "It is refused (409) when the document is already cancelled (inventory.cancel_already_cancelled), is not a posted receipt (inventory.cancel_not_receipt), has fewer of its goods in stock than it received (inventory.cancel_not_enough_stock, with received and available), was counted in the warehouse after it (inventory.cancel_counted_after), has a journal entry that was reversed (inventory.cancel_entry_reversed), has a debt that is paid at least in part (inventory.cancel_paid; for a caller with payments.out it names the payments to reverse, newest first, under payments with id, number and date, at most 20, and how many there are in all under paymentCount), has stock on hand with no value to take out (inventory.cancel_no_value) or its supplier's debt cannot be found (inventory.cancel_debt_unknown), or when the books are closed up to today (inventory.cancel_period_closed, with closedUntil). Every product at fault is named under products. Nothing is written when it is refused.");

        group.MapGet("/documents", async (
                string? kind,
                DateOnly? from,
                DateOnly? to,
                Guid? warehouseId,
                Guid? cursor,
                int? limit,
                bool? onTheWay,
                IStockDocumentService documents,
                ICostAccess costs,
                CancellationToken cancellationToken) =>
            {
                var result = await documents.ListAsync(
                    new StockDocumentFilter(kind, warehouseId, from, to, cursor, limit, onTheWay ?? false), cancellationToken);
                if (result.IsFailure)
                {
                    return InventoryProblems.Failure(result.Error!);
                }

                var seesCost = await costs.CanReadAsync(cancellationToken);
                return Results.Ok(new
                {
                    items = result.Value.Items.Select(row => InventoryWire.DocumentRow(row, seesCost)),
                    nextCursor = result.Value.NextCursor,
                });
            })
            .RequirePermission(InventoryPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Lists receipts, issues, transfers and opening stock, latest document date first, in keyset pages")
            .WithDescription("Filters: `kind` (receipt, issue, transfer, opening or legacy), `from` and `to` (yyyy-MM-dd, inclusive, on the document date) and `warehouseId` (either side of a transfer); `onTheWay=true` keeps the transfers that still have goods on the way. A row of a transfer sent in two steps also has transitState, received, differed and open: per line still open, productId, quantity and goingBack. A member limited to locations sees their own documents and the transfers from or to them. "
                + "Pass `nextCursor` back as `cursor`; `limit` is 1-200 (50 by default). `number` is null on a document older than the numbering. "
                + "`hasZeroCost` marks a received line at cost 0, or an issued or moved line that cost 0; it is left out without inventory.cost.read. A goods receipt also has `supplierName`, and `totalCost`: the value its lines brought into stock, without VAT, left out without inventory.cost.read. Stock counts have their own list, `/counts`.");

        MapDrafts(group);

        group.MapGet("/transfer-differences", async (
                DateOnly? from,
                DateOnly? to,
                Guid? fromWarehouseId,
                Guid? toWarehouseId,
                Guid? productId,
                string? reason,
                Guid? cursor,
                int? limit,
                IStockDocumentService documents,
                ICostAccess costs,
                CancellationToken cancellationToken) =>
            {
                var result = await documents.ListDifferencesAsync(
                    new TransferDifferenceFilter(from, to, fromWarehouseId, toWarehouseId, productId, reason, cursor, limit),
                    cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(InventoryWire.Differences(result.Value, await costs.CanReadAsync(cancellationToken)))
                    : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Lists the differences and losses of transfers, newest first, in keyset pages")
            .WithDescription("One row per sent line that was short or damaged at its first receipt, or was taken back or written off "
                + "with no receipt; goods noted as extra are rows of their own with no quantities. Always short + damaged = takenIn + "
                + "sentBack + writtenOff + stillOpen; neverArrived is the part of sentBack that the sender took back unconfirmed, and "
                + "goingBack the part of stillOpen. Filters: from and to (yyyy-MM-dd, inclusive, the day the difference was first "
                + "recorded), fromWarehouseId, toWarehouseId, productId and reason (short, damaged, wrong_goods, extra). count, "
                + "writtenOffCost and stillOpenCost are of every filtered row. Costs and the currency are left out without "
                + "inventory.cost.read. A member limited to locations sees the transfers from or to them.");

        group.MapGet("/documents/{id:guid}", async (
                Guid id,
                IStockDocumentService documents,
                ICostAccess costs,
                CancellationToken cancellationToken) =>
            {
                var result = await documents.GetAsync(id, cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(InventoryWire.Document(result.Value, await costs.CanReadAsync(cancellationToken)))
                    : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Read)
            .ScopeFiltered()
            .WithSummary("One receipt, issue, transfer or opening stock document with its lines")
            .WithDescription("A line shows the quantity and cost as entered: positive on an issue, and once per moved product on a transfer. A cancelled opening document also has reversalLines, the movements that took it back, with negative quantities and costs. Amounts are decimal strings, never JSON numbers. unitCost and totalCost are left out without inventory.cost.read.");

        group.MapPost("/documents/{id:guid}/receipts", async (
                Guid id,
                TransferReceiptBody body,
                HttpRequest request,
                IStockDocumentService documents,
                CancellationToken cancellationToken) =>
                await ActOnTransferAsync(
                    request,
                    InventoryWire.ToReceipt(body),
                    input => documents.ReceiveAsync(id, input, body.EmployeeId, cancellationToken)))
            .RequirePermission(InventoryPermissions.TransferReceive)
            .ScopeFiltered()
            .Idempotent<StockDocumentDetail>("inventory", Received)
            .WithSummary("Records what arrived of a transfer that is on the way")
            .WithDescription("The body is { lines: [{ lineNo, good, damagedIn, damagedBack, extra, reason, note }], wrongItems: [{ productId, quantity, note }], note, employeeId }; quantities are decimal strings. "
                + "Every line of the document is listed once by its lineNo, good included even when it is 0; good and damagedIn are taken into the target warehouse at the cost the goods were sent at, damagedBack stays on the way as going back, and what does not arrive is short (reason short or wrong_goods). More than is still expected is inventory.transfer_more_than_open; extra and wrongItems are noted only and never become stock. "
                + "The receipt is dated the company's today and refused in the closed period. A member limited to locations receives only at their own: at another target it is 403 access.out_of_scope. An Idempotency-Key header is required (inventory.idempotency_key_required). Refused on a transfer that was not sent in two steps (inventory.transfer_not_on_the_way) or has nothing left on the way (inventory.transfer_closed). The answer is the document with its receipts.");

        group.MapPost("/documents/{id:guid}/return-confirmations", async (
                Guid id,
                TransferReturnBody body,
                HttpRequest request,
                IStockDocumentService documents,
                CancellationToken cancellationToken) =>
                await ActOnTransferAsync(
                    request,
                    InventoryWire.ToReturn(body),
                    input => documents.ConfirmReturnAsync(id, input, body.EmployeeId, cancellationToken)))
            .RequirePermission(InventoryPermissions.TransferReceive)
            .ScopeFiltered()
            .Idempotent<StockDocumentDetail>("inventory", Received)
            .WithSummary("Confirms that goods sent back by the receiving side are in the sending warehouse again")
            .WithDescription("The body is { lines: [{ lineNo, quantity }], note, employeeId }; quantities are decimal strings and only the lines that came back are listed. "
                + "Each takes at most what is going back (more is inventory.transfer_more_than_open) and goes into the sending warehouse at the cost it was sent at; the rest stays going back. "
                + "A member limited to locations confirms only at their own: for another source it is 403 access.out_of_scope. The other rules are those of a receipt: an Idempotency-Key header is required, it is dated the company's today and refused in the closed period, and refused on a transfer not sent in two steps or with nothing left on the way. The answer is the document with its receipts.");

        group.MapPost("/documents/{id:guid}/returns", async (
                Guid id,
                TransferReturnBody body,
                HttpRequest request,
                IStockDocumentService documents,
                CancellationToken cancellationToken) =>
                await ActOnTransferAsync(
                    request,
                    InventoryWire.ToReturn(body),
                    input => documents.ReturnUnarrivedAsync(id, input, body.EmployeeId, cancellationToken)))
            .RequirePermission(InventoryPermissions.Write)
            .ScopeFiltered()
            .Idempotent<StockDocumentDetail>("inventory", Received)
            .WithSummary("Takes back into the sending warehouse goods of a transfer that never arrived")
            .WithDescription("The body is { lines: [{ lineNo, quantity }], note, employeeId }. Each takes at most what is on the way and not going back (more is inventory.transfer_more_than_open), at the cost it was sent at. It is also how a transfer that never left is closed. "
                + "A member limited to locations acts only at their own: for another source it is 403 access.out_of_scope. An Idempotency-Key header is required, it is dated the company's today and refused in the closed period. The answer is the document with its receipts.");

        group.MapPost("/documents/{id:guid}/write-offs", async (
                Guid id,
                TransferWriteOffBody body,
                HttpRequest request,
                IStockDocumentService documents,
                CancellationToken cancellationToken) =>
                await ActOnTransferAsync(
                    request,
                    InventoryWire.ToWriteOff(body),
                    input => documents.WriteOffAsync(id, input, body.EmployeeId, cancellationToken)))
            .RequirePermission(InventoryPermissions.TransferWriteOff)
            .ScopeFiltered()
            .Idempotent<StockDocumentDetail>("inventory", Received)
            .WithSummary("Writes off goods of a transfer as lost")
            .WithDescription("The body is { lines: [{ lineNo, neverArrived, goingBack }], note, employeeId }; neverArrived takes at most what is on the way and not going back, goingBack at most what is going back, and either may be left out. "
                + "The loss is booked at the cost the goods were sent at, at the sending warehouse, whose balance and average cost do not change. There is no undo. The right inventory.transfer.writeoff is held by Admin and by whom the Admin gives it to. "
                + "An Idempotency-Key header is required, it is dated the company's today and refused in the closed period. The answer is the document with its receipts.");

        group.MapGet("/balances", async (
                Guid warehouseId,
                Guid productId,
                IStockQuery stock,
                ICostAccess costs,
                IDataScope dataScope,
                CancellationToken cancellationToken) =>
            {
                var balance = await stock.GetBalanceAsync(warehouseId, productId, cancellationToken);

                // A member limited to locations may ask how much another shop has, never what it cost (GH #620).
                var seesCost = await costs.CanReadAsync(cancellationToken)
                    && (await dataScope.GetAsync(cancellationToken)).Allows(warehouseId);
                return Results.Ok(InventoryWire.Balance(balance, seesCost));
            })
            .RequirePermission(InventoryPermissions.Read)
            .ScopeOpen("decision 4: the quantity of any warehouse; cost only for the member's own")
            .WithSummary("The quantity and average cost of one product in one warehouse")
            .WithDescription("Amounts are decimal strings in the response body, never JSON numbers. totalCost and averageCost are left out without inventory.cost.read, and for a warehouse outside the locations of a member limited to some.");

        group.MapGet("/stock", async (
                Guid[] productId,
                Guid? warehouseId,
                IInventoryService inventory,
                CancellationToken cancellationToken) =>
            {
                var result = await inventory.StockQuantitiesAsync(productId, warehouseId, cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(result.Value.Select(InventoryWire.StockQuantity))
                    : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Read)
            .ScopeOpen("decision 4: the quantity of any warehouse, the split by series and state only for the member's own; no cost")
            .WithSummary("The quantity on hand of up to 100 products, per warehouse")
            .WithDescription("Repeat `productId` for each product, 1 to 100 different ids; `warehouseId` keeps one warehouse. Only quantities that are not zero are listed, reserved goods included, as decimal strings; an unknown product gives no row. A row of which some is of a series or not New also has `parts` (characteristic, state, canBeSold and quantity, adding up to the row) and `sellableQuantity`, the quantity in states that may be sold, reservations not taken off; for a member limited to locations, only rows of their own warehouses have them. No cost is in the answer.");

        group.MapGet("/stock/goods", async (Guid warehouseId, IInventoryService inventory, CancellationToken cancellationToken) =>
            {
                var result = await inventory.WarehouseGoodsAsync(warehouseId, cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(result.Value.Select(InventoryWire.WarehouseGoods))
                    : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Read)
            .RequirePermission(CatalogPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Everything that lies in one warehouse, with names: the goods of a stock count")
            .WithDescription("One row per product whose quantity in `warehouseId` is not zero, reserved goods included, as decimal strings, with its code, name and unit; not paged. A switched-off product that is still in stock is listed. A row of which some is of a series or not New also has `parts` and `sellableQuantity`, as in `/stock`. A member limited to locations may name only their own warehouses; another is 403 access.out_of_scope. No cost is in the answer.");

        group.MapGet("/stock/characteristics", async (
                Guid[] productId,
                Guid? warehouseId,
                IInventoryService inventory,
                CancellationToken cancellationToken) =>
            {
                var result = await inventory.CharacteristicStockAsync(productId, warehouseId, cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(result.Value.Select(InventoryWire.CharacteristicStock))
                    : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Read)
            .ScopeFiltered()
            .WithSummary("The quantity on hand of each characteristic value of up to 100 products, per warehouse")
            .WithDescription("Repeat `productId` for each product, 1 to 100 different ids; `warehouseId` keeps one warehouse. Only quantities that are not zero are listed, in the New state, reserved goods included, as decimal strings; a deactivated value that is still in stock is listed with isActive false. A member limited to locations sees their own warehouses, and naming another is 403 access.out_of_scope. No cost is in the answer.");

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
                ICostAccess costs,
                CancellationToken cancellationToken) =>
            {
                var sourceKey = SourceKey(sourceType, sourceId);
                if (sourceKey.IsFailure)
                {
                    return InventoryProblems.Failure(sourceKey.Error!);
                }

                var result = await inventory.ListMovementsAsync(
                    new MovementFilter(productId, warehouseId, limit, cursor, from, to, sourceKey.Value, Named: true),
                    cancellationToken);
                if (result.IsFailure)
                {
                    return InventoryProblems.Failure(result.Error!);
                }

                var seesCost = await costs.CanReadAsync(cancellationToken);
                return Results.Ok(new
                {
                    items = result.Value.Items.Select(movement => InventoryWire.Movement(
                        movement,
                        seesCost,
                        result.Value.WarehouseNames?.GetValueOrDefault(movement.WarehouseId),
                        result.Value.Documents?.GetValueOrDefault(movement.Id))),
                    nextCursor = result.Value.NextCursor,
                });
            })
            .RequirePermission(InventoryPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Lists stock movements, newest first, in keyset pages")
            .WithDescription("Pass `nextCursor` back as `cursor`; `limit` is 1-200 (50 by default); `from` and `to` (yyyy-MM-dd, inclusive, UTC days) bound when the movement happened. A member limited to locations sees the movements of their own, so one side of a transfer. "
                + "`sourceType` (`sales.invoice` or `sales.credit_note`) with `sourceId` lists only the movements that document posted; a draft or a document "
                + "without goods has none. `unitCost` and `totalCost` are left out without inventory.cost.read. `document` is { kind, id, number } of what "
                + "moved the goods: kind is receipt, issue, transfer, opening, count, invoice or credit_note, and a cancellation names the document it cancelled. It is left out for a "
                + "movement without a numbered document, and an invoice or credit note without sales.read.");

        group.MapGet("/settings", async (IInventoryService inventory, CancellationToken cancellationToken) =>
            {
                var result = await inventory.GetSettingsAsync(cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.SettingsManage)
            .ScopeRefused()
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
            .ScopeRefused()
            .WithSummary("Changes whether stock may go negative, whether a transfer is received in a second step and whether the company keeps series")
            .WithDescription("`requireTransferReceipt` and `useCharacteristics` are optional; left out, a switch stays as it is. Turning `requireTransferReceipt` off leaves the transfers already on the way as they are: they are received, returned or written off as before. Switching `useCharacteristics` off is refused while there is stock under a value of a characteristic (409 inventory.characteristics_in_stock, with `products`) or an unfinished order still has something to sell on a line naming one (409 inventory.characteristics_on_orders, with `orders`), and nothing in the request is saved then.");

        group.MapGet("/counts", async (
                string? status,
                Guid? warehouseId,
                DateOnly? from,
                DateOnly? to,
                int? limit,
                Guid? cursor,
                HttpContext http,
                IInventoryService inventory,
                CancellationToken cancellationToken) =>
            {
                // Without a limit this answers as it did before paging: up to 500 counts and no cursor.
                var filter = new CountFilter(status, warehouseId, from, to);
                if (limit is { } size)
                {
                    filter = filter with { Take = Math.Clamp(size, 1, CountFilter.ListTake), Cursor = cursor };
                }

                var result = await inventory.ListCountsAsync(filter, cancellationToken);
                if (result.IsFailure)
                {
                    return InventoryProblems.Failure(result.Error!);
                }

                if (limit is not null && result.Value.NextCursor is { } next)
                {
                    http.Response.Headers["Next-Cursor"] = next.ToString();
                }

                return Results.Ok(result.Value.Items.Select(InventoryWire.CountSummary));
            })
            .RequirePermission(InventoryPermissions.Read)
            .ScopeFiltered()
            .WithSummary("The company's stock counts, newest first (at most 500)")
            .WithDescription("Filters: status (draft or posted), warehouseId, and from/to (inclusive): the document date of a posted count, or the company's day the count was started when it has no document date. "
                + "With `limit` (1-500) the list comes in pages: pass the `Next-Cursor` response header back as `cursor`; the last page has none.");

        group.MapPost("/counts/unposted-documents", async (
                UnpostedSalesBody body,
                IInventoryService inventory,
                CancellationToken cancellationToken) =>
            {
                var result = await inventory.UnpostedSalesAsync(body.WarehouseId, body.ProductIds, cancellationToken);
                return result.IsSuccess ? Results.Ok(InventoryWire.UnpostedSales(result.Value)) : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Write)
            .ScopeFiltered()
            .WithSummary("The unposted invoices and returns that hold goods about to be counted")
            .WithDescription("The body is { warehouseId, productIds } with at most 500 products; it writes nothing and is a POST only for the length of the list. "
                + "The answer is { total, documents: [{ id, kind (invoice or credit_note), issueDate, customerId, goods: [{ productId, quantity }] }] }: "
                + "the drafts of that warehouse, not marked for deletion, with a line of one of the products; a price credit note is not one. "
                + "documents holds the newest 20 by issue date, total counts them all. It is a warning before a count is posted: posting a count is not refused because of them.");

        group.MapGet("/counts/{id:guid}", async (Guid id, IInventoryService inventory, CancellationToken cancellationToken) =>
            {
                var result = await inventory.GetCountAsync(id, cancellationToken);
                return result.IsSuccess ? Results.Ok(InventoryWire.Count(result.Value)) : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Read)
            .ScopeFiltered()
            .WithSummary("One stock count with its lines: counted, expected and their difference")
            .WithDescription("Expected and difference are null until the count is posted.");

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
            .ScopeFiltered()
            .Idempotent<StockCountView>("inventory", CountCreated)
            .WithSummary("Starts a stock count of a warehouse, with its counted lines")
            .WithDescription("A counted quantity is a decimal string, never a JSON number. An Idempotency-Key header makes a retry replay the same draft. "
                + "A line names a value of the product's characteristic as described for PUT /counts/{id}/lines.");

        group.MapPut("/counts/{id:guid}/lines", async (
                Guid id,
                IReadOnlyList<CountLineBody> body,
                IInventoryService inventory,
                CancellationToken cancellationToken,
                [FromQuery] int? version = null) =>
            {
                var lines = InventoryWire.ToCountLines(body);
                if (lines.IsFailure)
                {
                    return InventoryProblems.Failure(lines.Error!);
                }

                var result = await inventory.SetCountLinesAsync(id, lines.Value, version, cancellationToken);
                return result.IsSuccess ? Results.Ok(InventoryWire.Count(result.Value)) : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Write)
            .ScopeFiltered()
            .WithSummary("Replaces the counted lines of a draft stock count")
            .WithDescription(
                "A counted quantity is a decimal string, never a JSON number. A product already on the draft keeps the book quantity it was first "
                + "counted against, unless its line says recounted: true. In a company that uses characteristics (a series, say) a line of a "
                + "product that tracks one has characteristicId, or characteristic with the text, which adds a value the product does not have; "
                + "a product and its value are one line, and each value keeps its own book quantity. A line without one counts only goods the "
                + "books hold without a value, and the post takes it only down (inventory.characteristic_required). A save with faulty lines is "
                + "refused once for all of them, here and on POST /counts: each is listed in lineFaults with its number from 1 in what was sent, "
                + "its field and its code; quantities that are no decimal are refused before the rest, named in errors only. A version query that is not the stored one is refused with "
                + "inventory.count_stale, and a posted count refuses a change with inventory.count_posted.");

        group.MapPost("/counts/{id:guid}/post", async (
                Guid id,
                IInventoryService inventory,
                CancellationToken cancellationToken,
                [FromBody] CountPostBody? body = null) =>
            {
                var result = await inventory.PostCountAsync(id, body?.EmployeeId, body?.Version, cancellationToken);
                return result.IsSuccess ? Results.Ok(InventoryWire.Count(result.Value)) : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Write)
            .ScopeFiltered()
            .BodyMayBeMissing()
            .WithSummary("Posts the count: one count_adjustment per non-zero difference")
            .WithDescription(
                "Each difference is measured against the book quantity kept when the line was counted. When a balance is no longer that, the post "
                + "is refused with inventory.count_moved and names the products. A count with a line that cannot be posted is refused once for all "
                + "such lines: lineFaults lists each with its line from 1, field and code, and the answer's code is that of the first fault other "
                + "than moved stock. The count takes the next IV number, even when nothing differs. "
                + "openTransfers lists the goods on the way to and from the warehouse for the counted products; it warns and blocks nothing.");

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
                IStockDocumentService documents,
                CancellationToken cancellationToken) =>
            {
                var posting = InventoryWire.ToPosting(body, kind);
                if (posting.IsFailure)
                {
                    return InventoryProblems.Failure(posting.Error!);
                }

                var result = await documents.PostAsync(
                    posting.Value, body.EmployeeId, InventoryWire.Typed(body.Lines), cancellationToken);
                return result.IsSuccess ? Posted(result.Value) : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Write)
            .ScopeFiltered()
            .Idempotent<StockDocumentView>("inventory", Posted)
            .WithSummary(summary)
            .WithDescription("The body is { warehouseId, targetWarehouseId, lines: [{ productId, quantity, unitCost }], sourceKey, documentDate, supplierId, supplierDocumentNumber, comment }; quantity and unitCost are decimal strings, never JSON numbers. Posting the same sourceKey twice is inventory.already_posted; one that starts with sales: or inventory: is reserved and answers 422 inventory.source_key_reserved. A member limited to locations posts from and into their own (403 access.out_of_scope); a transfer goes to any warehouse. The answer carries the document's number (MD receipt, MX issue, YR transfer), its date and warnings: unit_cost_zero for a receipt line at cost 0, issue_cost_zero for an issued or moved line that cost 0. Without inventory.cost.read the movements carry no unitCost or totalCost and warnings is empty. "
                + "documentDate (yyyy-MM-dd) dates a receipt; without it the document is dated the company's today, and an issue or a transfer takes none. "
                + "A date after today is inventory.date_in_future, one before 2000-01-01 inventory.date_before_floor, and one on or before the latest posted count of a received product in the warehouse 409 inventory.counted_since. "
                + "supplierId names who the goods of a receipt came from: an active contact marked as a supplier, else inventory.supplier_unknown, inventory.not_a_supplier or 409 inventory.supplier_inactive; it may be left out. supplierDocumentNumber (at most 64 characters) is the number on the supplier's paper. A receipt and an issue take a comment of at most 500 characters. Neither text holds a control or invisible formatting character. None of the three can be changed after posting. "
                + "In a company that uses characteristics (a series, say) every line of a product that tracks one has characteristicId (inventory.characteristic_required, inventory.characteristic_not_found); a receipt may give characteristic, the text, instead. A company that does not use them answers 409 inventory.characteristics_off to either. A member limited to locations dates a receipt today: `documentDate` is left out or is the company's today, else 409 inventory.date_not_today.");

    /// <summary>Receipts and transfers that are saved and go on later (ERPCO-807).</summary>
    private static void MapDrafts(RouteGroupBuilder group)
    {
        group.MapGet("/documents/drafts", async (
                string? kind,
                Guid? warehouseId,
                Guid? cursor,
                int? limit,
                IStockDocumentService documents,
                ICostAccess costs,
                CancellationToken cancellationToken) =>
            {
                var result = await documents.ListDraftsAsync(new StockDraftFilter(kind, warehouseId, cursor, limit), cancellationToken);
                if (result.IsFailure)
                {
                    return InventoryProblems.Failure(result.Error!);
                }

                var seesCost = await costs.CanReadAsync(cancellationToken);
                return Results.Ok(new
                {
                    items = result.Value.Items.Select(row => InventoryWire.DraftRow(row, seesCost)),
                    nextCursor = result.Value.NextCursor,
                });
            })
            .RequirePermission(InventoryPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Lists the receipts and transfers that are saved and not posted, newest first, in keyset pages")
            .WithDescription("Filters: `kind` (receipt or transfer) and `warehouseId` (either side of a transfer). A draft has no number, moves no stock and is in no other list or report. `savedOn` is the draft's date: the one a receipt was saved with (`documentDate`), and for a transfer the day of the last save. `ageDays` the days since the first one, and `old` is true after 30; nothing removes a draft by itself. Drafts marked for deletion are listed with deletionMarked. `totalCost`, of a receipt, is left out without inventory.cost.read. A member limited to locations sees the drafts of their own warehouses only.");

        group.MapGet("/documents/drafts/count", async (IStockDocumentService documents, CancellationToken cancellationToken) =>
                Results.Ok(new { count = await documents.CountDraftsAsync(cancellationToken) }))
            .RequirePermission(InventoryPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Counts the receipts and transfers that are saved and not posted")
            .WithDescription("Drafts marked for deletion are not counted. The count takes no period: it is of every such draft, whatever its date. A member limited to locations gets the count of their own warehouses.");

        group.MapPost("/documents/drafts", async (
                StockDraftBody body,
                IStockDocumentService documents,
                CancellationToken cancellationToken) =>
            {
                var input = InventoryWire.ToDraft(body);
                if (input.IsFailure)
                {
                    return InventoryProblems.Failure(input.Error!);
                }

                var result = await documents.CreateDraftAsync(input.Value, cancellationToken);
                return result.IsSuccess ? DraftCreated(result.Value) : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Write)
            .ScopeFiltered()
            .Idempotent<StockDraftView>("inventory", DraftCreated)
            .WithSummary("Saves a receipt or a transfer to go on with later")
            .WithDescription("The body is { kind, warehouseId, targetWarehouseId, supplierId, supplierDocumentNumber, documentDate, comment, employeeId, lines: [{ productId, quantity, unitCost, stateId, characteristicId, characteristic }] }; quantity and unitCost are decimal strings and may be missing. `documentDate` (yyyy-MM-dd) is a receipt's date, the company's today when it is missing: a future day, a day before 2000, a date on a transfer and, for a member limited to locations, any day but today are refused. A value no document could hold is refused, and so is a cost or a sum of quantities above 99,999,999, every fault at once: `errors` points at each field and `faults` names the line, the product and the rule. Without employeeId it is the signed-in user's own. An Idempotency-Key header makes a retry replay the same draft.");

        group.MapGet("/documents/drafts/{id:guid}", async (
                Guid id, IStockDocumentService documents, ICostAccess costs, CancellationToken cancellationToken) =>
            {
                var result = await documents.GetDraftAsync(id, cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(InventoryWire.Draft(result.Value, await costs.CanReadAsync(cancellationToken)))
                    : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Read)
            .ScopeFiltered()
            .WithSummary("Returns a saved receipt or transfer with its lines")
            .WithDescription("Without inventory.cost.read a line has costTyped and no unitCost. A draft that was posted since answers 409 inventory.draft_posted with its number and documentId.");

        group.MapPut("/documents/drafts/{id:guid}", async (
                Guid id,
                StockDraftBody body,
                IStockDocumentService documents,
                ICostAccess costs,
                CancellationToken cancellationToken) =>
            {
                var input = InventoryWire.ToDraft(body);
                if (input.IsFailure)
                {
                    return InventoryProblems.Failure(input.Error!);
                }

                var seesCost = await costs.CanReadAsync(cancellationToken);
                var result = await documents.SaveDraftAsync(id, input.Value, body.Version, seesCost, cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(InventoryWire.Draft(result.Value, seesCost))
                    : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Write)
            .ScopeFiltered()
            .WithSummary("Replaces a saved receipt or transfer")
            .WithDescription("The body of the create with the version that was read; an older one is 409 inventory.draft_stale. The kind cannot change. Every colleague with the right in the same warehouse may go on with a draft. Without inventory.cost.read a line sent back with its id, the same product and no unitCost keeps the cost that was typed.");

        group.MapPost("/documents/drafts/{id:guid}/post", async (
                Guid id, StockDraftPostBody body, IStockDocumentService documents, CancellationToken cancellationToken) =>
            {
                var result = await documents.PostDraftAsync(id, body.Version, body.EmployeeId, body.DocumentDate, cancellationToken);
                return result.IsSuccess ? Posted(result.Value) : InventoryProblems.Failure(result.Error!);
            })
            .RequirePermission(InventoryPermissions.Write)
            .ScopeFiltered()
            .Idempotent<StockDocumentView>("inventory", Posted)
            .WithSummary("Posts a saved receipt or transfer")
            .WithDescription("The body is { version, employeeId, documentDate }; documentDate is for a receipt only and is the company's today when left out. The number and the date are given now, the document keeps the draft's id, and every rule of POST /receipts or /transfers holds. Whatever is missing on the draft is refused at once: `faults` names each line, its product and the rule. A second post is 409 inventory.draft_posted with the number, an older version 409 inventory.draft_stale, and a draft marked for deletion 409 inventory.draft_marked. Without employeeId it is the signed-in user's own.");

        MapMark("mark-for-deletion", marked: true, "Marks a saved receipt or transfer for deletion", "The draft stays in the list and can still be changed, but is not posted until the mark is taken off. Repeating the call changes nothing; a posted document is 409 inventory.draft_posted.");
        MapMark("unmark-for-deletion", marked: false, "Takes the deletion mark off a saved receipt or transfer", "Repeating the call changes nothing.");

        void MapMark(string action, bool marked, string summary, string description) =>
            group.MapPost($"/documents/drafts/{{id:guid}}/{action}", async (
                    Guid id, IStockDocumentService documents, ICostAccess costs, CancellationToken cancellationToken) =>
                {
                    var result = await documents.MarkDraftAsync(id, marked, cancellationToken);
                    return result.IsSuccess
                        ? Results.Ok(InventoryWire.Draft(result.Value, await costs.CanReadAsync(cancellationToken)))
                        : InventoryProblems.Failure(result.Error!);
                })
                .RequirePermission(InventoryPermissions.Write)
                .ScopeFiltered()
                .WithSummary(summary)
                .WithDescription(description);
    }

    /// <summary>The answer to a new draft; creating it records exactly this into its key row, inside its own transaction.</summary>
    private static IResult DraftCreated(StockDraftView draft) =>
        new CostAwareResult(
            StatusCodes.Status201Created,
            seesCost => Results.Created($"/api/inventory/documents/drafts/{draft.Summary.Id}", InventoryWire.Draft(draft, seesCost)));

    /// <summary>The answer to a new count; creating it records exactly this into its key row, inside its own transaction.</summary>
    private static IResult CountCreated(StockCountView count) =>
        Results.Created($"/api/inventory/counts/{count.Id}", InventoryWire.Count(count));

    /// <summary>The answer to a cancel: the document as it now is. The cancel records exactly this into its key row.</summary>
    private static IResult Cancelled(StockDocumentDetail document) =>
        new CostAwareResult(
            StatusCodes.Status200OK,
            seesCost => Results.Ok(InventoryWire.Document(document, seesCost)));

    /// <summary>The answer to a receipt: the document as it now is. The receipt records exactly this into its key row.</summary>
    private static IResult Received(StockDocumentDetail document) =>
        new CostAwareResult(
            StatusCodes.Status200OK,
            seesCost => Results.Ok(InventoryWire.Document(document, seesCost)));

    /// <summary>
    /// One action on a transfer on the way. The Idempotency-Key is required here, unlike on a posting: without it a plain retry of
    /// "5 arrived" would take in 10, and of a write-off would book the loss twice.
    /// </summary>
    private static async Task<IResult> ActOnTransferAsync<TInput>(
        HttpRequest request, Result<TInput> input, Func<TInput, Task<Result<StockDocumentDetail>>> act)
    {
        if (string.IsNullOrWhiteSpace(request.Headers[IdempotencyErrors.Header]))
        {
            return InventoryProblems.Failure(new Error(
                "inventory.idempotency_key_required",
                "This action needs an Idempotency-Key header, one for each press and the same on a retry of it."));
        }

        if (input.IsFailure)
        {
            return InventoryProblems.Failure(input.Error!);
        }

        var result = await act(input.Value);
        return result.IsSuccess ? Received(result.Value) : InventoryProblems.Failure(result.Error!);
    }

    /// <summary>The answer to a posting; the posting records exactly this into its key row, inside its own transaction.</summary>
    private static IResult Posted(StockDocumentView posted) =>
        new CostAwareResult(
            StatusCodes.Status201Created,
            seesCost => Results.Created("/api/inventory/movements", InventoryWire.Posting(posted, seesCost)));
}
