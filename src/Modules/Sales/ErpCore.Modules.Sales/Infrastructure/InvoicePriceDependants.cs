using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.Modules.Sales.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>
/// Sales' answer to the question Catalog asks before it unposts a price document (GH #775): which posted invoices carry a line that
/// took its price from that document? Orders, drafts and credit notes are not asked about: only a posted invoice stands on a price.
/// The total counts every such invoice, whoever asks, because the refusal must be true; the invoices that are <i>named</i> (number,
/// date, id) are only those the caller may read: they need <c>sales.read</c> and a shop inside the caller's locations. The query
/// reads the sales schema only and takes no lock of the company's prices, so it never waits for a second connection under Catalog's.
/// </summary>
internal sealed class InvoicePriceDependants(
    SalesDbContext db,
    IDataScope dataScope,
    ITenantAccessResolver access,
    TenantContext tenant) : IPriceDocumentDependants
{
    private const string InvoiceKindName = "Invoice";

    public async Task<PriceDocumentDependantsResult> PostedAsync(Guid priceDocumentId, int take, CancellationToken cancellationToken)
    {
        var posted = db.Invoices
            .AsNoTracking()
            .Where(invoice => invoice.Kind == InvoiceKind.Invoice
                && invoice.Status == InvoiceStatus.Posted
                && db.InvoiceLines.Any(line => line.InvoiceId == invoice.Id && line.PriceDocumentId == priceDocumentId));
        var total = await posted.CountAsync(cancellationToken);
        if (total == 0 || take <= 0)
        {
            return new PriceDocumentDependantsResult(total, []);
        }

        var mayRead = await AuthorizationSetup.HasPermissionAsync(access, tenant, SalesPermissions.Read, cancellationToken);
        if (!mayRead)
        {
            return new PriceDocumentDependantsResult(total, []);
        }

        var scope = await dataScope.GetAsync(cancellationToken);
        var visible = scope.IsRestricted
            ? posted.Where(invoice => scope.WarehouseIds.Contains(invoice.WarehouseId))
            : posted;
        var rows = await visible
            .OrderBy(invoice => invoice.IssueDate)
            .ThenBy(invoice => invoice.Number)
            .ThenBy(invoice => invoice.Id)
            .Take(take)
            .Select(invoice => new { invoice.Id, invoice.Number, invoice.IssueDate })
            .ToListAsync(cancellationToken);
        return new PriceDocumentDependantsResult(
            total,
            [.. rows.Select(row => new PriceDocumentDependant(InvoiceKindName, row.Id.Value, row.Number ?? string.Empty, row.IssueDate))]);
    }
}
