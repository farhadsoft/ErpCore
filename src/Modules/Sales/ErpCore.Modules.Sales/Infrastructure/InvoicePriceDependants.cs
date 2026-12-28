using System.Data.Common;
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
/// date, id) are only those the caller may read: they need <c>sales.read</c> and a shop inside the caller's locations. Those rights are
/// settled in <see cref="AccessAsync"/>, before Catalog opens its transaction; <see cref="PostedAsync"/> then reads on Catalog's own
/// connection and transaction, so no second connection is used while the company's price lock is held.
/// </summary>
internal sealed class InvoicePriceDependants(
    DbContextOptions<SalesDbContext> options,
    IDataScope dataScope,
    ITenantAccessResolver access,
    TenantContext tenant) : IPriceDocumentDependants
{
    private const string InvoiceKindName = "Invoice";

    public async Task<DependantsAccess> AccessAsync(CancellationToken cancellationToken)
    {
        if (!await AuthorizationSetup.HasPermissionAsync(access, tenant, SalesPermissions.Read, cancellationToken))
        {
            return DependantsAccess.Nothing;
        }

        var scope = await dataScope.GetAsync(cancellationToken);
        return new DependantsAccess(true, scope.IsRestricted ? [.. scope.WarehouseIds] : null);
    }

    public async Task<PriceDocumentDependantsResult> PostedAsync(
        Guid priceDocumentId,
        int take,
        DependantsAccess allowed,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(allowed);
        ArgumentNullException.ThrowIfNull(transaction);
        var connection = transaction.Connection
            ?? throw new ArgumentException("The transaction is not attached to a connection.", nameof(transaction));

        // A context of its own on the caller's connection and transaction (the way PinAsync does): nothing is saved, nothing is opened.
        await using var db = new SalesDbContext(options);
        db.Database.SetDbConnection(connection, contextOwnsConnection: false);
        _ = await db.Database.UseTransactionAsync(transaction, cancellationToken)
            ?? throw new ArgumentException("The transaction could not be joined.", nameof(transaction));

        var posted = db.Invoices
            .AsNoTracking()
            .Where(invoice => invoice.Kind == InvoiceKind.Invoice
                && invoice.Status == InvoiceStatus.Posted
                && db.InvoiceLines.Any(line => line.InvoiceId == invoice.Id && line.PriceDocumentId == priceDocumentId));
        var total = await posted.CountAsync(cancellationToken);
        if (total == 0)
        {
            return new PriceDocumentDependantsResult(0, [], []);
        }

        // The rows of the price document that are stood on: the same truth for every caller, like the total, and it names no invoice.
        var marked = db.InvoiceLines.AsNoTracking().Where(line => line.PriceDocumentId == priceDocumentId);
        var held = await marked
            .Where(line => posted.Any(invoice => invoice.Id == line.InvoiceId))
            .Select(line => line.ProductId)
            .Distinct()
            .ToListAsync(cancellationToken);
        if (take <= 0 || !allowed.MayName)
        {
            return new PriceDocumentDependantsResult(total, held, []);
        }

        var places = allowed.WarehouseIds;
        var visible = places is null ? posted : posted.Where(invoice => places.Contains(invoice.WarehouseId));
        var rows = await visible
            .OrderBy(invoice => invoice.IssueDate)
            .ThenBy(invoice => invoice.Number)
            .ThenBy(invoice => invoice.Id)
            .Take(take)
            .Select(invoice => new { invoice.Id, invoice.Number, invoice.IssueDate })
            .ToListAsync(cancellationToken);
        var ids = rows.Select(row => row.Id).ToList();
        var products = (await marked
                .Where(line => ids.Contains(line.InvoiceId))
                .Select(line => new { line.InvoiceId, line.ProductId })
                .Distinct()
                .ToListAsync(cancellationToken))
            .ToLookup(line => line.InvoiceId, line => line.ProductId);
        return new PriceDocumentDependantsResult(
            total,
            held,
            [.. rows.Select(row => new PriceDocumentDependant(
                InvoiceKindName, row.Id.Value, row.Number ?? string.Empty, row.IssueDate, [.. products[row.Id]]))]);
    }
}
