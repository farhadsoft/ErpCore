using ErpCore.Modules.Sales.Contracts;
using ErpCore.Modules.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Sales.Infrastructure;

internal sealed class SalesDocumentNumbers(SalesDbContext db) : ISalesDocumentNumbers
{
    public async Task<IReadOnlyDictionary<Guid, string>> FindAsync(
        IReadOnlyCollection<Guid> documentIds,
        CancellationToken cancellationToken)
    {
        var ids = documentIds.Select(id => new InvoiceId(id)).ToList();
        var documents = await db.Invoices.AsNoTracking()
            .Where(document => ids.Contains(document.Id) && document.Status == InvoiceStatus.Posted && document.Number != null)
            .Select(document => new { document.Id, document.Number })
            .ToListAsync(cancellationToken);
        return documents.ToDictionary(document => document.Id.Value, document => document.Number!);
    }
}
