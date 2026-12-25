using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Identity;

namespace ErpCore.Modules.Inventory.Domain;

/// <summary>
/// One outcome of one sent line in one action; a line that is short and damaged at once has two rows. Append-only, as its
/// <see cref="StockTransferReceipt"/> is. The sent line is the movement that took the goods out of the source; the row of a wrong
/// item has none. <see cref="Cost"/> is the part of the sent cost the row closes, and zero for a row that closes nothing.
/// </summary>
internal sealed class StockTransferReceiptLine : ITenantOwned
{
    private StockTransferReceiptLine()
    {
        Outcome = string.Empty;
    }

    public StockTransferReceiptLineId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public StockTransferReceiptId ReceiptId { get; private set; }

    public StockMovementId? SentMovementId { get; private set; }

    public Guid ProductId { get; private set; }

    public string Outcome { get; private set; }

    public decimal Quantity { get; private set; }

    /// <summary>The base currency's amount.</summary>
    public decimal Cost { get; private set; }

    public string? Reason { get; private set; }

    /// <summary>Free text, so it may name a person.</summary>
    [PersonalData]
    public string? Note { get; private set; }

    public static StockTransferReceiptLine Create(
        TenantId tenantId,
        StockTransferReceiptId receiptId,
        StockMovementId? sentMovementId,
        Guid productId,
        string outcome,
        decimal quantity,
        decimal cost,
        string? reason,
        string? note) =>
        new()
        {
            Id = StockTransferReceiptLineId.New(),
            TenantId = tenantId,
            ReceiptId = receiptId,
            SentMovementId = sentMovementId,
            ProductId = productId,
            Outcome = outcome,
            Quantity = quantity,
            Cost = cost,
            Reason = reason,
            Note = note,
        };
}
