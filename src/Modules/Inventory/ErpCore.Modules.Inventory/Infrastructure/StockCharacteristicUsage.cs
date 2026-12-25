using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// A value is held while a warehouse has any of it, below zero too, or while some of it was sent and has not arrived: a receipt takes
/// those goods in under it.
/// </summary>
internal sealed class StockCharacteristicUsage(InventoryDbContext db) : ICharacteristicStockQuery
{
    public async Task<bool> IsHeldAsync(Guid characteristicId, CancellationToken cancellationToken)
    {
        if (await db.BalanceParts.AnyAsync(
                part => part.CharacteristicId == characteristicId && part.Quantity != 0, cancellationToken))
        {
            return true;
        }

        var open = (await db.Documents
                .Where(document => document.TransitState == StockTransitStates.Open)
                .Select(document => document.Id)
                .ToListAsync(cancellationToken))
            .ConvertAll(id => id.Value);
        if (open.Count == 0)
        {
            return false;
        }

        var sent = await db.Movements.AsNoTracking()
            .Where(movement => open.Contains(movement.DocumentId) && movement.CharacteristicId == characteristicId
                && movement.Kind == StockMovementKinds.Transfer && movement.Quantity < 0)
            .Select(movement => new { movement.Id, movement.Quantity })
            .ToListAsync(cancellationToken);
        var ids = sent.ConvertAll(movement => (StockMovementId?)movement.Id);
        var closed = await db.TransferReceiptLines.AsNoTracking()
            .Where(row => ids.Contains(row.SentMovementId))
            .Select(row => new { row.SentMovementId, row.Outcome, row.Quantity })
            .ToListAsync(cancellationToken);
        return sent.Exists(movement => -movement.Quantity > SentLineProgress.Of(
            closed.Where(row => row.SentMovementId == movement.Id).Select(row => (row.Outcome, row.Quantity))).Closed);
    }
}
