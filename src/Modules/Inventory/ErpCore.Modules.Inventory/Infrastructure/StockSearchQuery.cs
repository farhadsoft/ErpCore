using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Records;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>The <c>IStockSearchQuery</c>: stock documents and counts for the global search.</summary>
internal sealed class StockSearchQuery(InventoryDbContext db, IDataScope dataScope) : IStockSearchQuery
{
    public async Task<IReadOnlyList<StockSearchHit>> ReceiptsAsync(StockSearch search, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(search);
        var patterns = LikePattern.ContainsWords(search.Text);
        var suppliers = search.Suppliers.Select(id => (Guid?)id).ToList();
        var documents = (await SeenAsync(StockMovementKinds.Receipt, cancellationToken)).Where(document =>
            (document.Number != null && patterns.All(pattern => EF.Functions.Like(LikePattern.Folded(document.Number), pattern)))
            || (document.SupplierDocumentNumber != null
                && patterns.All(pattern => EF.Functions.Like(LikePattern.Folded(document.SupplierDocumentNumber), pattern)))
            || suppliers.Contains(document.SupplierId)
            || (document.SupplierName != null
                && patterns.All(pattern => EF.Functions.Like(LikePattern.Folded(document.SupplierName), pattern))));
        return await HitsAsync(documents, search.Limit, cancellationToken);
    }

    public Task<IReadOnlyList<StockSearchHit>> IssuesAsync(StockSearch search, CancellationToken cancellationToken) =>
        NumberedAsync(StockMovementKinds.Issue, search, cancellationToken);

    public Task<IReadOnlyList<StockSearchHit>> TransfersAsync(StockSearch search, CancellationToken cancellationToken) =>
        NumberedAsync(StockMovementKinds.Transfer, search, cancellationToken);

    public Task<IReadOnlyList<StockSearchHit>> OpeningsAsync(StockSearch search, CancellationToken cancellationToken) =>
        NumberedAsync(StockMovementKinds.Opening, search, cancellationToken);

    public async Task<IReadOnlyList<StockSearchHit>> CountsAsync(StockSearch search, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(search);
        var patterns = LikePattern.ContainsWords(search.Text);
        var counts = db.Counts.AsNoTracking()
            .Seen(await dataScope.GetAsync(cancellationToken))
            // Posting gives a count its number and its date together.
            .Where(count => count.Number != null && count.DocumentDate != null
                && patterns.All(pattern => EF.Functions.Like(LikePattern.Folded(count.Number), pattern)));
        var found = await counts
            .OrderByDescending(count => count.Id)
            .Take(search.Limit)
            .Select(count => new { count.Id, count.Number, count.DocumentDate })
            .ToListAsync(cancellationToken);
        return [.. found.Select(count => new StockSearchHit(count.Id.Value, count.Number, count.DocumentDate!.Value))];
    }

    private async Task<IQueryable<StockDocument>> SeenAsync(string kind, CancellationToken cancellationToken) =>
        db.Documents.AsNoTracking()
            .Seen(await dataScope.GetAsync(cancellationToken))
            .Where(document => document.Kind == kind);

    private async Task<IReadOnlyList<StockSearchHit>> NumberedAsync(string kind, StockSearch search, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(search);
        var patterns = LikePattern.ContainsWords(search.Text);
        var documents = (await SeenAsync(kind, cancellationToken)).Where(document =>
            document.Number != null && patterns.All(pattern => EF.Functions.Like(LikePattern.Folded(document.Number), pattern)));
        return await HitsAsync(documents, search.Limit, cancellationToken);
    }

    private static async Task<IReadOnlyList<StockSearchHit>> HitsAsync(
        IQueryable<StockDocument> documents,
        int limit,
        CancellationToken cancellationToken)
    {
        // As the list orders them: by date, and the later of one day first.
        var found = await documents
            .OrderByDescending(document => document.DocumentDate)
            .ThenByDescending(document => document.Id)
            .Take(limit)
            .Select(document => new
            {
                document.Id,
                document.Number,
                document.DocumentDate,
                document.SupplierId,
                document.SupplierName,
                document.SupplierDocumentNumber,
            })
            .ToListAsync(cancellationToken);
        return
        [
            .. found.Select(document => new StockSearchHit(
                document.Id.Value,
                document.Number,
                document.DocumentDate,
                document.SupplierId,
                document.SupplierName,
                document.SupplierDocumentNumber)),
        ];
    }
}
