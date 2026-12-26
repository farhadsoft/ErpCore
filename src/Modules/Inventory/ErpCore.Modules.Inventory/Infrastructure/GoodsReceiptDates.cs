using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// <see cref="IGoodsReceiptDates"/> over the posted documents that were not cancelled. The return of sold goods is no document here, and no
/// supplier is owed for it. A class of its own: Payments asks it, and the posting service asks Payments.
/// </summary>
internal sealed class GoodsReceiptDates(InventoryDbContext db) : IGoodsReceiptDates
{
    public async Task<DateOnly?> EarliestBeforeAsync(DateOnly day, CancellationToken cancellationToken) =>
        await db.Documents.AsNoTracking()
            .Where(document => document.Kind == StockMovementKinds.Receipt
                && document.Status == StockDocumentStatus.Posted
                && document.CancelledAt == null
                && document.DocumentDate < day)
            .MinAsync(document => (DateOnly?)document.DocumentDate, cancellationToken);
}
