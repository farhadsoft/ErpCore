using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// The movements one posting, or one action on a transfer, writes under one document: numbered in order, dated alike, each with its
/// event. Nothing is saved here.
/// </summary>
internal sealed class MovementBatch(
    InventoryDbContext db,
    TenantId tenantId,
    Guid documentId,
    int firstLineNo,
    Currency currency,
    DateTimeOffset occurredAt,
    DateOnly date,
    string? sourceKey,
    Guid? userId)
{
    private readonly List<StockMovement> movements = [];
    private readonly List<StockMoved> events = [];
    private int lineNo = firstLineNo;

    public IReadOnlyList<StockMovement> Movements => movements;

    public IReadOnlyList<StockMoved> Events => events;

    /// <summary>One movement and its event. The balance it changes is the caller's to apply.</summary>
    public void Record(
        WarehouseId warehouse,
        Guid productId,
        string kind,
        decimal quantity,
        decimal unitCost,
        decimal totalCost,
        Guid? state = null)
    {
        var movement = StockMovement.Create(
            tenantId,
            documentId,
            lineNo++,
            kind,
            warehouse,
            productId,
            quantity,
            unitCost,
            totalCost,
            occurredAt,
            date,
            sourceKey,
            userId,
            state is { } added ? new StockStateId(added) : null);
        db.Movements.Add(movement);
        movements.Add(movement);
        events.Add(new StockMoved(
            movement.Id.Value,
            tenantId,
            documentId,
            kind,
            warehouse.Value,
            productId,
            quantity,
            new Money(totalCost, currency),
            occurredAt,
            sourceKey,
            userId,
            date));
    }

    /// <summary>
    /// The incoming side of a transfer at a cost already known: into the balance, into the part of the state the goods were sent in,
    /// and as a movement. It is built here alone, whether the transfer is posted in one step or received later.
    /// </summary>
    public void TransferIn(StockPostingService.LockedParts parts, StockBalance target, Guid? state, decimal quantity, decimal cost)
    {
        // The part before the balance: a first state other than New starts its New part from what the balance held.
        parts.Move(target, state, quantity);
        target.Apply(StockCosting.ReceiveAtCost(target.State, quantity, cost));
        Record(
            target.WarehouseId,
            target.ProductId,
            StockMovementKinds.Transfer,
            quantity,
            StockCosting.Round(cost / quantity, StockCosting.UnitDecimals),
            cost,
            state);
    }
}
