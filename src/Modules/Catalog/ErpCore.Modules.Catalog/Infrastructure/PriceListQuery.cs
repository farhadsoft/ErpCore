using System.Data.Common;
using System.Linq.Expressions;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Catalog.Domain;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Catalog.Infrastructure;

/// <summary>
/// The <c>IPriceListQuery</c> the sales module asks for the lists a document may use and the prices in one of them. The cost list is left
/// out for everyone, whatever their permissions: a document never sells at cost by picking a list.
/// </summary>
internal sealed class PriceListQuery(CatalogDbContext db, DbContextOptions<CatalogDbContext> options, ITenantContext tenant) : IPriceListQuery
{
    internal static readonly Expression<Func<PriceList, PriceListInfo>> Info =
        list => new PriceListInfo(list.Id.Value, list.Name, list.IsDefault, list.Currency);

    public async Task<IReadOnlyList<PriceListInfo>> ListAsync(CancellationToken cancellationToken) =>
        await db.PriceLists
            .AsNoTracking()
            .WithoutCost()
            .OrderByDescending(list => list.IsDefault)
            .ThenBy(list => list.Name)
            .ThenBy(list => list.Id)
            .Select(Info)
            .ToListAsync(cancellationToken);

    public Task<PriceListInfo?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.PriceLists
            .AsNoTracking()
            .WithoutCost()
            .Where(list => list.Id == new PriceListId(id))
            .Select(Info)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, PriceListPrice>> PricesAsync(
        Guid priceListId,
        IReadOnlyCollection<Guid> productIds,
        DateOnly onDate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(productIds);
        if (productIds.Count == 0)
        {
            return new Dictionary<Guid, PriceListPrice>();
        }

        var list = new PriceListId(priceListId);
        var sellable = db.PriceLists.WithoutCost();
        var wanted = productIds.Select(id => new ProductId(id)).ToArray();
        // (list, product, date) is unique, so the latest date names exactly one row per product.
        var rows = await db.PriceListItems
            .AsNoTracking()
            .Where(item => sellable.Any(own => own.Id == item.PriceListId))
            .Where(item => item.PriceListId == list && wanted.Contains(item.ProductId) && item.ValidFrom <= onDate)
            .GroupBy(item => item.ProductId)
            .Select(items => items.OrderByDescending(item => item.ValidFrom).First())
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(row => row.ProductId.Value, row => new PriceListPrice(row.UnitPrice, row.ValidFrom, row.SourceDocumentId?.Value));
    }

    public async Task<IReadOnlySet<Guid>> PinAsync(
        IReadOnlyCollection<Guid> priceDocumentIds,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(priceDocumentIds);
        ArgumentNullException.ThrowIfNull(transaction);
        if (tenant.Current is not { } tenantId)
        {
            throw new InvalidOperationException("Pinning price documents needs a company.");
        }

        if (priceDocumentIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var connection = transaction.Connection
            ?? throw new ArgumentException("The transaction is not attached to a connection.", nameof(transaction));

        // A context of its own on the caller's connection and transaction (the way Inventory joins a posting): the lock and the read
        // below are part of the invoice posting and end with it. Nothing here is saved.
        await using var joined = new CatalogDbContext(options);
        joined.Database.SetDbConnection(connection, contextOwnsConnection: false);
        _ = await joined.Database.UseTransactionAsync(transaction, cancellationToken)
            ?? throw new ArgumentException("The transaction could not be joined.", nameof(transaction));

        await PriceLock.TakeSharedAsync(joined, tenantId, cancellationToken);

        // Read after the lock, as its own statement: under READ COMMITTED this sees an unposting that committed while the lock was awaited.
        var wanted = priceDocumentIds.Select(id => new PriceSettingDocumentId(id)).ToArray();
        var posted = await joined.PriceSettingDocuments
            .AsNoTracking()
            .Where(document => wanted.Contains(document.Id) && document.Status == PriceSettingStatus.Posted)
            .Select(document => document.Id)
            .ToListAsync(cancellationToken);
        return posted.Select(id => id.Value).ToHashSet();
    }

    public Task<IReadOnlyDictionary<ProductOnDate, PriceListPrice>> PricesAsync(
        Guid priceListId,
        IReadOnlyCollection<ProductOnDate> wanted,
        CancellationToken cancellationToken) =>
        PriceHistory.OnDatesAsync(
            db,
            db.PriceLists.WithoutCost().Where(list => list.Id == new PriceListId(priceListId)),
            wanted,
            cancellationToken);
}
