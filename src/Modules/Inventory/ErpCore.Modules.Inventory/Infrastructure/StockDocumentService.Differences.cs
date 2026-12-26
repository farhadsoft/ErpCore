using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>The report of transfer differences and losses (transfer plan 3.11): a read of documents, actions and sent lines.</summary>
internal sealed partial class StockDocumentService
{
    public async Task<Result<TransferDifferenceList>> ListDifferencesAsync(
        TransferDifferenceFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (filter.Reason is { } reason && !TransferReasons.All.Contains(reason))
        {
            return Invalid<TransferDifferenceList>("reason", "The reason is short, damaged, wrong_goods or extra.");
        }

        if (filter.From > filter.To)
        {
            return Invalid<TransferDifferenceList>("from", "The period starts after it ends.");
        }

        var all = await DifferencesAsync(filter, cancellationToken);
        var currency = (await profiles.GetCurrentAsync(cancellationToken))?.BaseCurrency ?? new Currency("XXX");

        var start = 0;
        if (filter.Cursor is { } cursor)
        {
            var at = all.FindIndex(row => row.Difference.RowId == cursor);
            if (at < 0)
            {
                return Invalid<TransferDifferenceList>("cursor", "The cursor is not of this report.");
            }

            start = at + 1;
        }

        var take = filter.All ? all.Count : Math.Clamp(filter.Limit ?? StockDocumentFilter.PageDefault, 1, StockDocumentFilter.PageMax);
        List<TransferDifferenceRow> page = [.. all.Skip(start).Take(take)];
        return Result.Success(new TransferDifferenceList(
            page,
            start + page.Count < all.Count && page.Count > 0 ? page[^1].Difference.RowId : null,
            all.Count,
            all.Sum(row => row.Difference.Figures?.WrittenOffCost ?? 0m),
            all.Sum(row => row.Difference.Figures?.StillOpenCost ?? 0m),
            currency));
    }

    /// <summary>Every row the filters leave, the newest difference first.</summary>
    private async Task<List<TransferDifferenceRow>> DifferencesAsync(
        TransferDifferenceFilter filter, CancellationToken cancellationToken)
    {
        // A member tied to shops reads the transfers from or to their own warehouses (transfer plan 3.6).
        var scope = await dataScope.GetAsync(cancellationToken);
        var documents = db.Documents.AsNoTracking().Seen(scope).Where(document => document.TransitState != null);
        if (filter.FromWarehouseId is { } from)
        {
            var source = new WarehouseId(from);
            documents = documents.Where(document => document.WarehouseId == source);
        }

        if (filter.ToWarehouseId is { } to)
        {
            WarehouseId? target = new WarehouseId(to);
            documents = documents.Where(document => document.TargetWarehouseId == target);
        }

        // Only transfers with a difference recorded inside the period are read at all; the rows are then filtered one by one.
        var differing = db.TransferReceiptLines.AsNoTracking().Where(row => row.Outcome != TransferOutcomes.Good);
        if (filter.ProductId is { } product)
        {
            differing = differing.Where(row => row.ProductId == product);
        }

        var candidates = db.TransferReceipts.AsNoTracking().Where(receipt => differing.Any(row => row.ReceiptId == receipt.Id));
        if (filter.From is { } first)
        {
            candidates = candidates.Where(receipt => receipt.ReceiptDate >= first);
        }

        if (filter.To is { } last)
        {
            candidates = candidates.Where(receipt => receipt.ReceiptDate <= last);
        }

        var headers = await documents
            .Where(document => candidates.Any(receipt => receipt.DocumentId == document.Id))
            .ToListAsync(cancellationToken);
        if (headers.Count == 0)
        {
            return [];
        }

        // The actions are read before their rows: a row is committed with its action, so the two cannot disagree.
        var documentIds = headers.ConvertAll(document => document.Id);
        var receipts = await db.TransferReceipts.AsNoTracking()
            .Where(receipt => documentIds.Contains(receipt.DocumentId))
            .ToListAsync(cancellationToken);
        var receiptIds = receipts.ConvertAll(receipt => receipt.Id);
        var rows = await db.TransferReceiptLines.AsNoTracking()
            .Where(row => receiptIds.Contains(row.ReceiptId))
            .ToListAsync(cancellationToken);
        var ids = documentIds.ConvertAll(id => id.Value);
        var movements = await db.Movements.AsNoTracking()
            .Where(movement => ids.Contains(movement.DocumentId)
                && movement.Kind == StockMovementKinds.Transfer && movement.Quantity < 0m)
            .OrderBy(movement => movement.LineNo)
            .ToListAsync(cancellationToken);

        var sent = movements.ToLookup(movement => movement.DocumentId);
        var actions = receipts.ToLookup(receipt => receipt.DocumentId);
        var documentOf = receipts.ToDictionary(receipt => receipt.Id, receipt => receipt.DocumentId);
        var written = rows.ToLookup(row => documentOf[row.ReceiptId]);

        var found = new List<TransferDifferenceRow>();
        foreach (var document in headers)
        {
            var lines = sent[document.Id.Value]
                .Select(movement => new SentLine(
                    movement.Id, movement.ProductId, -movement.Quantity, -movement.TotalCost, default))
                .ToList();
            found.AddRange(TransferDifferences.Of(lines, [.. actions[document.Id]], [.. written[document.Id]])
                .Select(difference => new TransferDifferenceRow(
                    document.Id.Value,
                    document.Number ?? string.Empty,
                    document.DocumentDate,
                    document.WarehouseId.Value,
                    document.TargetWarehouseId!.Value.Value,
                    difference)));
        }

        return
        [
            .. found
                .Where(row => filter.From is not { } day || row.Difference.Recorded.Date >= day)
                .Where(row => filter.To is not { } day || row.Difference.Recorded.Date <= day)
                .Where(row => filter.ProductId is not { } wanted || row.Difference.ProductId == wanted)
                .Where(row => filter.Reason is not { } reason || row.Difference.Reasons.Contains(reason))
                .OrderByDescending(row => row.Difference.Recorded.At)
                .ThenByDescending(row => row.DocumentId)
                .ThenBy(row => row.Difference.LineNo ?? int.MaxValue)
                .ThenBy(row => row.Difference.RowId),
        ];
    }
}
