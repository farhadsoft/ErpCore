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
        Guid? state = null,
        Guid? characteristic = null,
        string? ownSourceKey = null)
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
            ownSourceKey ?? sourceKey,
            userId,
            state is { } added ? new StockStateId(added) : null,
            characteristic);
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
            ownSourceKey ?? sourceKey,
            userId,
            date));
    }

    /// <summary>
    /// The incoming side of a transfer at a cost already known: into the balance, into the part of the characteristic and state the
    /// goods were sent with, and as a movement. It is built here alone, whether the transfer is posted in one step or received later.
    /// </summary>
    public void TransferIn(
        StockPostingService.LockedParts parts, StockBalance target, Guid? characteristic, Guid? state, decimal quantity, decimal cost)
    {
        // The part before the balance: a first characteristic or state starts the plain New part from what the balance held.
        parts.Move(target, characteristic, state, quantity);
        target.Apply(StockCosting.ReceiveAtCost(target.State, quantity, cost));
        RecordTransferIn(target.WarehouseId, target.ProductId, characteristic, state, quantity, cost);
    }

    /// <summary>
    /// The two movements of goods written off on the way, at what they cost when sent: back in as the transfer's incoming side, and
    /// out as an issue under a source key of its own, which the ledger books as a loss. No balance is touched: the goods were never in
    /// the warehouse again, and an issue through the costing would take them at today's average.
    /// </summary>
    public void WriteOff(
        WarehouseId warehouse,
        Guid productId,
        Guid? characteristic,
        Guid? state,
        decimal quantity,
        decimal cost,
        string issueSourceKey)
    {
        RecordTransferIn(warehouse, productId, characteristic, state, quantity, cost);
        Record(
            warehouse,
            productId,
            StockMovementKinds.Issue,
            -quantity,
            UnitCost(quantity, cost),
            -cost,
            state,
            characteristic,
            issueSourceKey);
    }

    /// <summary>The one place the incoming movement of a transfer is written.</summary>
    private void RecordTransferIn(
        WarehouseId warehouse, Guid productId, Guid? characteristic, Guid? state, decimal quantity, decimal cost) =>
        Record(warehouse, productId, StockMovementKinds.Transfer, quantity, UnitCost(quantity, cost), cost, state, characteristic);

    private static decimal UnitCost(decimal quantity, decimal cost) => StockCosting.Round(cost / quantity, StockCosting.UnitDecimals);
}
