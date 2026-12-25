using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Reporting.Infrastructure;

/// <summary>
/// The only way a report reaches the two contract reads that answer with a cost and check no permission themselves. Every method asks
/// <see cref="ICostAccess"/> first and reads nothing when the answer is no; <c>CostReadGateTests</c> keeps both rules.
/// </summary>
internal sealed class CostReads(ICostAccess access, ISalesCostQuery salesCosts, ICostPriceListQuery costList)
{
    public static readonly Error Denied = new("reporting.cost_denied", "This report shows costs, and you may not read them.");

    /// <summary>The booked cost per document and product; a credit note's is positive.</summary>
    public async Task<Result<IReadOnlyList<SalesDocumentCost>>> BookedAsync(
        IReadOnlyCollection<Guid> invoiceIds,
        IReadOnlyCollection<Guid> creditNoteIds,
        CancellationToken cancellationToken)
    {
        if (!await access.CanReadAsync(cancellationToken))
        {
            return Result.Failure<IReadOnlyList<SalesDocumentCost>>(Denied);
        }

        return Result.Success(await salesCosts.CostsAsync(invoiceIds, creditNoteIds, cancellationToken));
    }

    /// <summary>The company's cost list, or null when it has none.</summary>
    public async Task<Result<PriceListInfo?>> CostListAsync(CancellationToken cancellationToken)
    {
        if (!await access.CanReadAsync(cancellationToken))
        {
            return Result.Failure<PriceListInfo?>(Denied);
        }

        return Result.Success(await costList.FindAsync(cancellationToken));
    }

    /// <summary>The prices of the cost list; a pair without one is absent.</summary>
    public async Task<Result<IReadOnlyDictionary<ProductOnDate, PriceListPrice>>> CostListPricesAsync(
        IReadOnlyCollection<ProductOnDate> wanted,
        CancellationToken cancellationToken)
    {
        if (!await access.CanReadAsync(cancellationToken))
        {
            return Result.Failure<IReadOnlyDictionary<ProductOnDate, PriceListPrice>>(Denied);
        }

        return Result.Success(await costList.PricesAsync(wanted, cancellationToken));
    }
}
