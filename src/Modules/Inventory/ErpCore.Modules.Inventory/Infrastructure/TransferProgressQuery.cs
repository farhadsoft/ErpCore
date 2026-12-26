using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// Sent, taken in, written off and on the way, per transfer, product and characteristic. One statement, so that it is one moment: the
/// receipts are read with the movements they close. Row level security keeps it to the company.
/// </summary>
internal sealed class TransferProgressQuery(InventoryDbContext db) : ITransferProgressQuery
{
    public async Task<IReadOnlyList<TransferProgress>> OfAsync(
        IReadOnlyCollection<Guid> documentIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(documentIds);
        if (documentIds.Count == 0)
        {
            return [];
        }

        Guid[] ids = [.. documentIds];
        string[] takenIn = [TransferOutcomes.Good, TransferOutcomes.DamagedIn];
        string[] lost = [TransferOutcomes.LostOpen, TransferOutcomes.LostGoingBack];
        string[] closing = [.. TransferOutcomes.Closing];

        var rows = await db.Database
            .SqlQuery<Row>(
                $"""
                SELECT d.id AS document_id, d.number, d.document_date,
                       m.product_id, m.characteristic_id,
                       SUM(-m.quantity) AS sent,
                       SUM(CASE WHEN d.transit_state IS NULL THEN -m.quantity ELSE COALESCE(r.taken_in, 0) END) AS taken_in,
                       SUM(COALESCE(r.written_off, 0)) AS written_off,
                       SUM(CASE WHEN d.transit_state IS NULL THEN 0 ELSE -m.quantity - COALESCE(r.closed, 0) END) AS on_the_way
                FROM inventory.stock_documents d
                JOIN inventory.stock_movements m ON m.document_id = d.id AND m.kind = {StockMovementKinds.Transfer} AND m.quantity < 0
                LEFT JOIN LATERAL (
                    SELECT SUM(l.quantity) FILTER (WHERE l.outcome = ANY({takenIn})) AS taken_in,
                           SUM(l.quantity) FILTER (WHERE l.outcome = ANY({lost})) AS written_off,
                           SUM(l.quantity) FILTER (WHERE l.outcome = ANY({closing})) AS closed
                    FROM inventory.stock_transfer_receipt_lines l
                    WHERE l.sent_movement_id = m.id
                ) r ON TRUE
                WHERE d.id = ANY({ids})
                GROUP BY d.id, d.number, d.document_date, m.product_id, m.characteristic_id
                """)
            .ToListAsync(cancellationToken);

        return
        [
            .. rows.Select(row => new TransferProgress(
                row.DocumentId,
                row.Number,
                row.DocumentDate,
                row.ProductId,
                row.CharacteristicId,
                row.Sent,
                row.TakenIn,
                row.WrittenOff,
                row.OnTheWay)),
        ];
    }

    private sealed record Row(
        Guid DocumentId,
        string Number,
        DateOnly DocumentDate,
        Guid ProductId,
        Guid? CharacteristicId,
        decimal Sent,
        decimal TakenIn,
        decimal WrittenOff,
        decimal OnTheWay);
}
