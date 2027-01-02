using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Domain;

/// <summary>The kinds that can be saved and go on later (ERPCO-807).</summary>
internal static class StockDraftKinds
{
    /// <summary>After this many days a draft is called old. Nothing removes it by itself.</summary>
    public const int OldAfterDays = 30;

    public static bool Contains(string? kind) => kind is StockMovementKinds.Receipt or StockMovementKinds.Transfer;
}

/// <summary>What a draft says besides its lines, checked and named by the service; <c>Date</c> is the receipt's chosen date, else the company's day of this save.</summary>
internal sealed record StockDraftHeader(
    DateOnly Date,
    WarehouseId WarehouseId,
    WarehouseId? TargetWarehouseId,
    Guid? SupplierId,
    string? SupplierName,
    string? SupplierDocumentNumber,
    string? Comment,
    Guid EmployeeId,
    string EmployeeName);

/// <summary>
/// One line of a draft as it was typed: a quantity or a cost may still be missing. It is no movement, holds no stock, and is removed
/// when the draft is posted, because the movements are the lines of a posted document.
/// </summary>
internal sealed class StockDocumentDraftLine : ITenantOwned
{
    private StockDocumentDraftLine()
    {
    }

    public StockDocumentDraftLineId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public StockDocumentId DocumentId { get; private set; }

    /// <summary>The place of the line on the draft, from 1.</summary>
    public int LineNo { get; private set; }

    public Guid ProductId { get; private set; }

    public decimal? Quantity { get; private set; }

    /// <summary>The typed cost of one unit, of a receipt only.</summary>
    public decimal? UnitCost { get; private set; }

    public Guid? StateId { get; private set; }

    public Guid? CharacteristicId { get; private set; }

    /// <summary>A value typed as text; the product gets it when the draft is posted, not before.</summary>
    public string? Characteristic { get; private set; }

    public static StockDocumentDraftLine Create(
        TenantId tenantId,
        StockDocumentId documentId,
        int lineNo,
        Guid productId,
        decimal? quantity,
        decimal? unitCost,
        Guid? stateId,
        Guid? characteristicId,
        string? characteristic) =>
        new()
        {
            Id = StockDocumentDraftLineId.New(),
            TenantId = tenantId,
            DocumentId = documentId,
            LineNo = lineNo,
            ProductId = productId,
            Quantity = quantity,
            UnitCost = unitCost,
            StateId = stateId,
            CharacteristicId = characteristicId,
            Characteristic = characteristic,
        };
}
