using ErpCore.Infrastructure.Records;
using ErpCore.Modules.Catalog.Contracts;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Catalog.Infrastructure;

/// <summary>The <c>IPriceDocumentSearchQuery</c>.</summary>
internal sealed class PriceDocumentSearchQuery(CatalogDbContext db) : IPriceDocumentSearchQuery
{
    public async Task<IReadOnlyList<PriceDocumentSearchHit>> ByNumberAsync(string text, int limit, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var patterns = LikePattern.ContainsWords(text);
        var found = await db.PriceSettingDocuments.AsNoTracking()
            .Where(document => document.Number != null && patterns.All(pattern => EF.Functions.Like(LikePattern.Folded(document.Number), pattern)))
            .OrderByDescending(document => document.DocumentDate)
            .ThenByDescending(document => document.CreatedAt)
            .Take(limit)
            .Select(document => new { document.Id, document.Number, document.DocumentDate })
            .ToListAsync(cancellationToken);
        return [.. found.Select(document => new PriceDocumentSearchHit(document.Id.Value, document.Number!, document.DocumentDate))];
    }
}
