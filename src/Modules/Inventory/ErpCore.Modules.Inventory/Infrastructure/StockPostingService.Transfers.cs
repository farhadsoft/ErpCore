using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

internal sealed partial class StockPostingService
{
    /// <summary>
    /// Records what the receiving side says arrived of a transfer that is on the way. What is taken in goes into the target at its
    /// part of the sent cost; what is short or sent back moves nothing and stays on the way.
    /// </summary>
    internal Task<Result<IReadOnlyList<StockMoved>>> ReceiveTransferAsync(
        StockDocument document,
        TransferReceiptInput input,
        EmployeeSummary employee,
        LockedClosingDate closing,
        CancellationToken cancellationToken) =>
        ActOnTransferAsync(
            document,
            TransferReceiptKinds.Received,
            sent => TransferReceiving.Plan(sent, input),
            [.. input.WrongItems.Select(item => item.ProductId).Distinct()],
            input.Note,
            employee,
            closing,
            cancellationToken);

    /// <summary>
    /// The sending warehouse confirms goods that are going back: in again at the source, at their part of the sent cost. The rest
    /// stays going back.
    /// </summary>
    internal Task<Result<IReadOnlyList<StockMoved>>> ConfirmTransferReturnAsync(
        StockDocument document,
        TransferReturnInput input,
        EmployeeSummary employee,
        LockedClosingDate closing,
        CancellationToken cancellationToken) =>
        ActOnTransferAsync(
            document, TransferReceiptKinds.Returned, sent => TransferClosing.ConfirmReturn(sent, input), [], input.Note, employee,
            closing, cancellationToken);

    /// <summary>The sending warehouse takes back what never arrived, or never left: in again at the source at the sent cost.</summary>
    internal Task<Result<IReadOnlyList<StockMoved>>> ReturnUnarrivedTransferAsync(
        StockDocument document,
        TransferReturnInput input,
        EmployeeSummary employee,
        LockedClosingDate closing,
        CancellationToken cancellationToken) =>
        ActOnTransferAsync(
            document, TransferReceiptKinds.Returned, sent => TransferClosing.ReturnUnarrived(sent, input), [], input.Note, employee,
            closing, cancellationToken);

    /// <summary>Goods on the way are given up as lost, at the cost they were sent at; no balance changes.</summary>
    internal Task<Result<IReadOnlyList<StockMoved>>> WriteOffTransferAsync(
        StockDocument document,
        TransferWriteOffInput input,
        EmployeeSummary employee,
        LockedClosingDate closing,
        CancellationToken cancellationToken) =>
        ActOnTransferAsync(
            document, TransferReceiptKinds.WrittenOff, sent => TransferClosing.WriteOff(sent, input), [], input.Note, employee,
            closing, cancellationToken);

    /// <summary>
    /// One action on a transfer that is on the way, on the transaction in which <see cref="StockDocumentService"/> holds the lock of
    /// its header and has seen it open: what is open is computed here, from what earlier actions wrote, so a second action sees the
    /// first one's rows. The action's movements, its record and its rows are saved, and the document closes when nothing of it is left
    /// on the way. The lock order is company, document, balances; a write-off takes no balance.
    /// </summary>
    private async Task<Result<IReadOnlyList<StockMoved>>> ActOnTransferAsync(
        StockDocument document,
        string kind,
        Func<IReadOnlyList<SentLine>, Result<IReadOnlyList<TransferOutcomeRow>>> plan,
        IReadOnlyList<Guid> namedProducts,
        string? note,
        EmployeeSummary employee,
        LockedClosingDate closing,
        CancellationToken cancellationToken)
    {
        var company = await CompanyAsync(cancellationToken);
        if (company.IsFailure)
        {
            return Result.Failure<IReadOnlyList<StockMoved>>(company.Error!);
        }

        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("A transfer is acted on inside the caller's transaction.");
        }

        var (tenantId, currency, timeZone) = company.Value;

        var id = document.Id.Value;
        var movements = await db.Movements.AsNoTracking()
            .Where(movement => movement.DocumentId == id)
            .OrderBy(movement => movement.LineNo)
            .ToListAsync(cancellationToken);
        var sent = await SentLinesAsync(document.Id, movements, cancellationToken);

        var planned = plan(sent);
        if (planned.IsFailure)
        {
            // Planned again with the products named, so the refusal says them; read only for a refusal (decision 174).
            var named = await products.GetManyAsync([.. sent.Select(line => line.ProductId).Distinct()], cancellationToken);
            sent = [.. sent.Select(line => named.TryGetValue(line.ProductId, out var product)
                ? line with { Product = $"{product.Code} {product.Name}" }
                : line)];
            return Result.Failure<IReadOnlyList<StockMoved>>(plan(sent).Error!);
        }

        foreach (var productId in namedProducts)
        {
            // Through the company's own catalog: the database's keys do not look at the company.
            if (await products.GetAsync(productId, cancellationToken) is null)
            {
                return Result.Failure<IReadOnlyList<StockMoved>>(ProductNotFound());
            }
        }

        // One closing per sent line, whatever its outcomes: what is taken in good and damaged, or lost of either kind.
        var closed = planned.Value
            .Where(row => TransferOutcomes.Closing.Contains(row.Outcome, StringComparer.Ordinal))
            .GroupBy(row => row.Line!.MovementId)
            .Select(group => new
            {
                group.First().ProductId,
                group.First().Line!.StateId,
                group.First().Line!.CharacteristicId,
                Quantity = group.Sum(row => row.Quantity),
                Cost = group.Sum(row => row.Cost),
            })
            .ToList();
        var writingOff = kind == TransferReceiptKinds.WrittenOff;

        // A receipt takes goods into the target; a return takes them back into the source; a write-off leaves both alone.
        var into = kind == TransferReceiptKinds.Received ? document.TargetWarehouseId!.Value.Value : document.WarehouseId.Value;
        List<(Guid Warehouse, Guid Product)> pairs = writingOff
            ? []
            : [.. closed.Select(line => line.ProductId).Distinct().Order().Select(product => (into, product))];
        var rules = await RulesAsync(tenantId, cancellationToken);
        var balances = pairs.Count == 0 ? [] : await LockAsync(pairs, tenantId, cancellationToken);

        // Dated the day it is recorded, never back: a closed period never changes, and a day already closed takes nothing. Read after
        // the locks, so an action that waited behind an opening load is recorded after that opening, which a cancel of it goes by.
        var now = clock.UtcNow;
        var today = CompanyTime.Today(now, timeZone);
        if (ClosedPeriod.Refusal(today, closing) is { } dayClosed)
        {
            return Result.Failure<IReadOnlyList<StockMoved>>(dayClosed);
        }

        var parts = await PartsAsync(pairs, tenantId, rules, cancellationToken);
        var receipt = StockTransferReceipt.Create(
            tenantId,
            document.Id,
            kind,
            today,
            tenant.UserId,
            now,
            employee.Id,
            employee.Name,
            TransferReceiving.Clean(note));

        var batch = new MovementBatch(
            db, tenantId, id, movements[^1].LineNo + 1, currency, now, today, sourceKey: null, tenant.UserId);
        foreach (var line in closed)
        {
            if (writingOff)
            {
                batch.WriteOff(
                    document.WarehouseId, line.ProductId, line.CharacteristicId, line.StateId, line.Quantity, line.Cost,
                    $"inventory:writeoff:{receipt.Id.Value}");
            }
            else
            {
                batch.TransferIn(parts, balances[(into, line.ProductId)], line.CharacteristicId, line.StateId, line.Quantity, line.Cost);
            }
        }

        if (!FitsColumns(batch.Movements, balances.Values, parts))
        {
            return Result.Failure<IReadOnlyList<StockMoved>>(StockLimits.BalanceOutOfRange());
        }

        db.TransferReceipts.Add(receipt);
        db.TransferReceiptLines.AddRange(planned.Value.Select(row => StockTransferReceiptLine.Create(
            tenantId,
            receipt.Id,
            row.Line?.MovementId,
            row.ProductId,
            row.Outcome,
            row.Quantity,
            row.Cost,
            row.Reason,
            row.Note)));

        if (sent.Sum(line => line.Open) - closed.Sum(line => line.Quantity) == 0m)
        {
            document.CloseTransit();
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result.Success(batch.Events);
    }

    /// <summary>
    /// The sent lines of a transfer, in the order the document shows them, and how far each is. A sent line is a movement of kind
    /// transfer that took goods out; every later movement of the document is not a line.
    /// </summary>
    private async Task<List<SentLine>> SentLinesAsync(
        StockDocumentId documentId,
        IReadOnlyList<StockMovement> movements,
        CancellationToken cancellationToken)
    {
        var done = await (
                from row in db.TransferReceiptLines.AsNoTracking()
                join receipt in db.TransferReceipts.AsNoTracking() on row.ReceiptId equals receipt.Id
                where receipt.DocumentId == documentId && row.SentMovementId != null
                select new { row.SentMovementId, row.Outcome, row.Quantity })
            .ToListAsync(cancellationToken);
        var byLine = done.ToLookup(row => row.SentMovementId!.Value, row => (row.Outcome, row.Quantity));

        return
        [
            .. movements
                .Where(movement => movement.Kind == StockMovementKinds.Transfer && movement.Quantity < 0m)
                .Select(movement => new SentLine(
                    movement.Id,
                    movement.ProductId,
                    -movement.Quantity,
                    -movement.TotalCost,
                    SentLineProgress.Of(byLine[movement.Id]),
                    movement.StateId?.Value,
                    movement.CharacteristicId)),
        ];
    }
}
