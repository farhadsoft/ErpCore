using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Inventory.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Inventory.Infrastructure;

/// <summary>
/// A product is used by stock once it moved or is on a count. A draft count, receipt or transfer counts too: its lines keep a quantity without a unit, so
/// it would be read in the new one. Removing the line releases the product. Whether it is used does not depend on the caller; which
/// documents are named does: those of the caller's warehouses, for who may read stock.
/// </summary>
internal sealed class StockProductUsage(
    InventoryDbContext db,
    IDataScope dataScope,
    ITenantProfileQuery profiles,
    ITenantAccessResolver access,
    TenantContext caller) : IProductUsageQuery
{
    public async Task<IReadOnlyList<ProductUse>> UsesAsync(Guid productId, CancellationToken cancellationToken)
    {
        var reads = await AuthorizationSetup.HasPermissionAsync(access, caller, InventoryPermissions.Read, cancellationToken);
        var scope = await dataScope.GetAsync(cancellationToken);
        var own = scope.Warehouses();
        var uses = new List<ProductUse>();

        var countLines = db.CountLines.AsNoTracking().Where(line => line.ProductId == productId);
        if (await countLines.AnyAsync(line => db.Counts.Any(count => count.Id == line.StockCountId && count.Status == StockCountStatus.Draft), cancellationToken))
        {
            var holding = db.Counts.AsNoTracking()
                .Where(count => count.Status == StockCountStatus.Draft && countLines.Any(line => line.StockCountId == count.Id));
            var unseen = !reads || (scope.IsRestricted && await holding.AnyAsync(count => !own.Contains(count.WarehouseId), cancellationToken));
            var drafts = reads
                ? await holding.Seen(scope)
                    .OrderBy(count => count.CreatedAt)
                    .Take(ProductUse.Shown + 1)
                    .Select(count => new { count.CreatedAt, count.WarehouseId })
                    .ToListAsync(cancellationToken)
                : [];
            var zone = (await profiles.GetCurrentAsync(cancellationToken))?.TimeZone ?? CompanyTime.Utc;
            var names = await WarehouseNamesAsync([.. drafts.Select(count => count.WarehouseId)], cancellationToken);
            uses.Add(Use(ProductUseKinds.CountDraft, [.. drafts.Select(count =>
                new ProductUseDocument(null, CompanyTime.Today(count.CreatedAt, zone), names.GetValueOrDefault(count.WarehouseId)))], unseen));
        }

        var draftLines = db.DraftLines.AsNoTracking().Where(line => line.ProductId == productId);
        if (await draftLines.AnyAsync(cancellationToken))
        {
            // The context leaves drafts out of Documents unless a read asks for them.
            var kinds = await db.Documents.IgnoreQueryFilters().AsNoTracking()
                .Where(document => draftLines.Any(line => line.DocumentId == document.Id))
                .Select(document => document.Kind)
                .Distinct()
                .ToListAsync(cancellationToken);
            // A draft is its source warehouse's alone, as in the drafts list: a member of a transfer's target cannot open it.
            foreach (var kind in kinds.Order(StringComparer.Ordinal))
            {
                var holding = db.Documents.IgnoreQueryFilters().AsNoTracking()
                    .Where(document => document.Kind == kind && draftLines.Any(line => line.DocumentId == document.Id));
                var unseen = !reads || (scope.IsRestricted && await holding.AnyAsync(document => !own.Contains(document.WarehouseId), cancellationToken));
                var drafts = reads
                    ? await holding
                        .Where(document => !scope.IsRestricted || own.Contains(document.WarehouseId))
                        .OrderBy(document => document.DocumentDate)
                        .ThenBy(document => document.CreatedAt)
                        .Take(ProductUse.Shown + 1)
                        .Select(document => new { document.DocumentDate, document.WarehouseId, document.DeletionMarked })
                        .ToListAsync(cancellationToken)
                    : [];
                var names = await WarehouseNamesAsync([.. drafts.Select(document => document.WarehouseId)], cancellationToken);
                uses.Add(Use(
                    kind == StockMovementKinds.Transfer ? ProductUseKinds.TransferDraft : ProductUseKinds.ReceiptDraft,
                    [.. drafts.Select(document =>
                        new ProductUseDocument(null, document.DocumentDate, names.GetValueOrDefault(document.WarehouseId), document.DeletionMarked))],
                    unseen));
            }
        }

        // A posted count that found no difference moved nothing and is still read in the product's unit.
        if (await countLines.AnyAsync(line => db.Counts.Any(count => count.Id == line.StockCountId && count.Status == StockCountStatus.Posted), cancellationToken))
        {
            var posted = reads
                ? await db.Counts.AsNoTracking().Seen(scope)
                    .Where(count => count.Status == StockCountStatus.Posted && countLines.Any(line => line.StockCountId == count.Id))
                    .OrderBy(count => count.Number)
                    .Take(ProductUse.Shown + 1)
                    .Select(count => new ProductUseDocument(count.Number, count.DocumentDate, null))
                    .ToListAsync(cancellationToken)
                : [];
            uses.Add(Use(ProductUseKinds.Count, posted));
        }

        var movements = db.Movements.AsNoTracking().Where(movement => movement.ProductId == productId);
        if (await movements.AnyAsync(cancellationToken))
        {
            uses.Add(Use(ProductUseKinds.Stock, reads ? await MovedByAsync(movements.Seen(scope), cancellationToken) : []));
        }

        return uses;
    }

    /// <summary>
    /// The first numbered documents that made these movements, in one query. A sale, a count and the oldest movements have no
    /// numbered stock document, however many they are, so they are left out before the first ones are taken.
    /// </summary>
    private async Task<List<ProductUseDocument>> MovedByAsync(IQueryable<StockMovement> movements, CancellationToken cancellationToken)
    {
        // SQL, because a movement names its document by a plain id, which EF does not match to the document's typed one.
        var numbered = db.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM inventory.stock_documents WHERE number IS NOT NULL");
        var ids = (await movements
                .Where(movement => numbered.Contains(movement.DocumentId))
                .GroupBy(movement => movement.DocumentId)
                .OrderBy(group => group.Min(movement => movement.OccurredAt))
                .ThenBy(group => group.Key)
                .Select(group => group.Key)
                .Take(ProductUse.Shown + 1)
                .ToListAsync(cancellationToken))
            .ConvertAll(id => new StockDocumentId(id));
        return ids.Count == 0
            ? []
            : await db.Documents.AsNoTracking()
                .Where(document => ids.Contains(document.Id))
                .OrderBy(document => document.DocumentDate)
                .ThenBy(document => document.Number)
                .Select(document => new ProductUseDocument(document.Number, document.DocumentDate, null))
                .ToListAsync(cancellationToken);
    }

    /// <summary>One more than are shown is read, to tell whether there are others.</summary>
    private static ProductUse Use(string kind, List<ProductUseDocument> read, bool unseen = false) =>
        new(kind, [.. read.Take(ProductUse.Shown)], read.Count > ProductUse.Shown, unseen);

    private async Task<Dictionary<WarehouseId, string>> WarehouseNamesAsync(List<WarehouseId> ids, CancellationToken cancellationToken) =>
        ids.Count == 0
            ? []
            : await db.Warehouses.AsNoTracking()
                .Where(warehouse => ids.Contains(warehouse.Id))
                .ToDictionaryAsync(warehouse => warehouse.Id, warehouse => warehouse.Name, cancellationToken);
}
