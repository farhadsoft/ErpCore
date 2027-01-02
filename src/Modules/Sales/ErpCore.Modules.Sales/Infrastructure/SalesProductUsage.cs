using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.Modules.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>
/// A product is used by sales once it is on a posted invoice (a service has no stock movement, so this is its only record) or on an
/// open order, whose line keeps a quantity without a unit and may reserve stock. A draft invoice keeps its unit and is checked at
/// posting. Whether it is used does not depend on the caller; which documents are named does: those of the caller's warehouses,
/// for who may read sales.
/// </summary>
internal sealed class SalesProductUsage(
    SalesDbContext db,
    IDataScope dataScope,
    ITenantAccessResolver access,
    TenantContext caller) : IProductUsageQuery
{
    public async Task<IReadOnlyList<ProductUse>> UsesAsync(Guid productId, CancellationToken cancellationToken)
    {
        var reads = await AuthorizationSetup.HasPermissionAsync(access, caller, SalesPermissions.Read, cancellationToken);
        var scope = await dataScope.GetAsync(cancellationToken);
        var own = scope.WarehouseIds.ToList();
        var uses = new List<ProductUse>();

        var orders = db.Orders.AsNoTracking().Where(order =>
            order.Status == SalesOrderStatus.Draft && db.OrderLines.Any(line => line.OrderId == order.Id && line.ProductId == productId));
        if (await orders.AnyAsync(cancellationToken))
        {
            // An order without a warehouse belongs to no shop, so a limited member does not see it.
            var seen = scope.IsRestricted
                ? orders.Where(order => order.WarehouseId != null && own.Contains(order.WarehouseId.Value))
                : orders;
            var unseen = !reads || (scope.IsRestricted
                && await orders.AnyAsync(order => order.WarehouseId == null || !own.Contains(order.WarehouseId.Value), cancellationToken));
            var named = reads
                ? await seen.OrderBy(order => order.Number)
                    .Take(ProductUse.Shown + 1)
                    .Select(order => new ProductUseDocument(order.Number, order.OrderDate, null, order.DeletionMarked))
                    .ToListAsync(cancellationToken)
                : [];
            uses.Add(Use(ProductUseKinds.OpenOrder, named, unseen));
        }

        var invoices = db.Invoices.AsNoTracking().Where(invoice =>
            invoice.Status != InvoiceStatus.Draft && db.InvoiceLines.Any(line => line.InvoiceId == invoice.Id && line.ProductId == productId));
        if (await invoices.AnyAsync(cancellationToken))
        {
            var seen = scope.IsRestricted ? invoices.Where(invoice => own.Contains(invoice.WarehouseId)) : invoices;
            var named = reads
                ? await seen.OrderBy(invoice => invoice.IssueDate)
                    .ThenBy(invoice => invoice.Number)
                    .Take(ProductUse.Shown + 1)
                    .Select(invoice => new ProductUseDocument(invoice.Number, invoice.IssueDate, null))
                    .ToListAsync(cancellationToken)
                : [];
            uses.Add(Use(ProductUseKinds.Sale, named));
        }

        return uses;
    }

    /// <summary>One more than are shown is read, to tell whether there are others.</summary>
    private static ProductUse Use(string kind, List<ProductUseDocument> read, bool unseen = false) =>
        new(kind, [.. read.Take(ProductUse.Shown)], read.Count > ProductUse.Shown, unseen);
}
