using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// A value is held while a warehouse has any of it, below zero too, or while some of it was sent and has not arrived: a receipt takes
/// those goods in under it.
/// </summary>
internal sealed class StockCharacteristicUsage(InventoryDbContext db) : ICharacteristicStockQuery, ICharacteristicSwitchQuery
{
    public async Task<bool> IsOnAsync(CancellationToken cancellationToken) =>
        await db.Settings.AnyAsync(settings => settings.UseCharacteristics, cancellationToken);

    public async Task<IReadOnlySet<Guid>> HeldAsync(IReadOnlyCollection<Guid> characteristicIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(characteristicIds);
        var wanted = characteristicIds.Distinct().Select(id => (Guid?)id).ToList();
        var held = await HeldPartsAsync(
            db.BalanceParts.Where(part => wanted.Contains(part.CharacteristicId)),
            db.Movements.Where(movement => wanted.Contains(movement.CharacteristicId)),
            cancellationToken);
        return held.Select(row => row.Characteristic).ToHashSet();
    }

    /// <summary>How many products of the company have stock under any value.</summary>
    public async Task<int> ProductsHeldAsync(CancellationToken cancellationToken)
    {
        var held = await HeldPartsAsync(
            db.BalanceParts.Where(part => part.CharacteristicId != null),
            db.Movements.Where(movement => movement.CharacteristicId != null),
            cancellationToken);
        return held.Select(row => row.Product).Distinct().Count();
    }

    private async Task<List<(Guid Product, Guid Characteristic)>> HeldPartsAsync(
        IQueryable<StockBalancePart> parts,
        IQueryable<StockMovement> movements,
        CancellationToken cancellationToken)
    {
        var held = (await parts.AsNoTracking()
                .Where(part => part.Quantity != 0)
                .Select(part => new { part.ProductId, part.CharacteristicId })
                .Distinct()
                .ToListAsync(cancellationToken))
            .ConvertAll(part => (part.ProductId, part.CharacteristicId!.Value));

        var open = (await db.Documents
                .Where(document => document.TransitState == StockTransitStates.Open)
                .Select(document => document.Id)
                .ToListAsync(cancellationToken))
            .ConvertAll(id => id.Value);
        if (open.Count == 0)
        {
            return held;
        }

        var sent = await movements.AsNoTracking()
            .Where(movement => open.Contains(movement.DocumentId)
                && movement.Kind == StockMovementKinds.Transfer && movement.Quantity < 0)
            .Select(movement => new { movement.Id, movement.ProductId, movement.CharacteristicId, movement.Quantity })
            .ToListAsync(cancellationToken);
        var ids = sent.ConvertAll(movement => (StockMovementId?)movement.Id);
        var closed = await db.TransferReceiptLines.AsNoTracking()
            .Where(row => ids.Contains(row.SentMovementId))
            .Select(row => new { row.SentMovementId, row.Outcome, row.Quantity })
            .ToListAsync(cancellationToken);
        var closedByLine = closed.ToLookup(row => row.SentMovementId, row => (row.Outcome, row.Quantity));
        held.AddRange(sent
            .Where(movement => -movement.Quantity > SentLineProgress.Of(closedByLine[movement.Id]).Closed)
            .Select(movement => (movement.ProductId, movement.CharacteristicId!.Value)));
        return held;
    }
}
