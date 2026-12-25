using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

internal sealed partial class StockPostingService
{
    /// <summary>
    /// Records what the receiving side says arrived of a transfer that is on the way, on the transaction in which
    /// <see cref="StockDocumentService"/> holds the lock of its header and has seen it open. What is taken in goes into the target at its
    /// part of the sent cost; what is short or sent back moves nothing and stays on the way. The receipt and its rows are saved here,
    /// and the document closes when nothing of it is left on the way. The lock order is company, document, balances.
    /// </summary>
    internal async Task<Result<IReadOnlyList<StockMoved>>> ReceiveTransferAsync(
        StockDocument document,
        TransferReceiptInput input,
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
            throw new InvalidOperationException("A transfer is received inside the caller's transaction.");
        }

        var (tenantId, currency, timeZone) = company.Value;

        var id = document.Id.Value;
        var movements = await db.Movements.AsNoTracking()
            .Where(movement => movement.DocumentId == id)
            .OrderBy(movement => movement.LineNo)
            .ToListAsync(cancellationToken);
        var sent = await SentLinesAsync(document.Id, movements, cancellationToken);

        var planned = TransferReceiving.Plan(sent, input);
        if (planned.IsFailure)
        {
            return Result.Failure<IReadOnlyList<StockMoved>>(planned.Error!);
        }

        foreach (var productId in input.WrongItems.Select(item => item.ProductId).Distinct())
        {
            // Through the company's own catalog: the database's keys do not look at the company.
            if (await products.GetAsync(productId, cancellationToken) is null)
            {
                return Result.Failure<IReadOnlyList<StockMoved>>(ProductNotFound(productId));
            }
        }

        // One movement in per sent line, whatever it took in good and damaged.
        var taken = planned.Value
            .Where(row => row.Outcome is TransferOutcomes.Good or TransferOutcomes.DamagedIn)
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
        var target = document.TargetWarehouseId!.Value.Value;
        List<(Guid Warehouse, Guid Product)> pairs =
            [.. taken.Select(line => line.ProductId).Distinct().Order().Select(product => (target, product))];
        var rules = await RulesAsync(tenantId, cancellationToken);
        var balances = pairs.Count == 0 ? [] : await LockAsync(pairs, tenantId, cancellationToken);

        // Dated the day it is recorded, never back: a closed period never changes, and a day already closed takes nothing. Read after
        // the locks, so a receipt that waited behind an opening load is recorded after that opening, which a cancel of it goes by.
        var now = clock.UtcNow;
        var today = CompanyTime.Today(now, timeZone);
        if (ClosedPeriod.Refusal(today, closing) is { } closed)
        {
            return Result.Failure<IReadOnlyList<StockMoved>>(closed);
        }

        var parts = await PartsAsync(pairs, tenantId, rules, cancellationToken);

        var batch = new MovementBatch(
            db, tenantId, id, movements[^1].LineNo + 1, currency, now, today, sourceKey: null, tenant.UserId);
        foreach (var line in taken)
        {
            batch.TransferIn(parts, balances[(target, line.ProductId)], line.CharacteristicId, line.StateId, line.Quantity, line.Cost);
        }

        if (!FitsColumns(batch.Movements, balances.Values, parts))
        {
            return Result.Failure<IReadOnlyList<StockMoved>>(StockLimits.BalanceOutOfRange());
        }

        var receipt = StockTransferReceipt.Create(
            tenantId,
            document.Id,
            TransferReceiptKinds.Received,
            today,
            tenant.UserId,
            now,
            employee.Id,
            employee.Name,
            TransferReceiving.Clean(input.Note));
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

        var open = sent.Sum(line => line.Open) - taken.Sum(line => line.Quantity);
        if (open == 0m)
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
