using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Application;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>The <c>ISalesCostQuery</c>: the movements Sales posted for its documents, found by the source key it stamps on them.</summary>
internal sealed class SalesCostQuery(InventoryDbContext db, ITenantProfileQuery profiles) : ISalesCostQuery
{
    public async Task<IReadOnlyList<SalesDocumentCost>> CostsAsync(
        IReadOnlyCollection<Guid> invoiceIds,
        IReadOnlyCollection<Guid> creditNoteIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(invoiceIds);
        ArgumentNullException.ThrowIfNull(creditNoteIds);

        // Goods leave on an invoice (negative movements) and come back on a credit note (positive ones).
        var documents = new Dictionary<string, (Guid Id, int Sign)>(StringComparer.Ordinal);
        foreach (var id in invoiceIds)
        {
            documents[MovementSources.KeyFor(MovementSources.SalesInvoice, id)!] = (id, -1);
        }

        foreach (var id in creditNoteIds)
        {
            documents[MovementSources.KeyFor(MovementSources.SalesCreditNote, id)!] = (id, 1);
        }

        if (documents.Count == 0)
        {
            return [];
        }

        // Plan I: bound a report read so a runaway query is cancelled, not left holding a connection.
        db.Database.SetCommandTimeout(TimeSpan.FromSeconds(60));
        var currency = (await profiles.GetCurrentAsync(cancellationToken)
            ?? throw new InvalidOperationException("A sales cost is read inside a company.")).BaseCurrency;
        var keys = documents.Keys.ToArray();
        var totals = await db.Movements
            .AsNoTracking()
            .Where(movement => movement.SourceKey != null && keys.Contains(movement.SourceKey))
            .GroupBy(movement => new { movement.SourceKey, movement.ProductId })
            .Select(group => new { group.Key.SourceKey, group.Key.ProductId, Cost = group.Sum(movement => movement.TotalCost) })
            .ToListAsync(cancellationToken);

        return [.. totals.Select(total =>
        {
            var (id, sign) = documents[total.SourceKey!];
            return new SalesDocumentCost(id, total.ProductId, new Money(sign * total.Cost, currency));
        })];
    }
}
