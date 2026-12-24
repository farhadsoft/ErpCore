using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Contracts;

/// <summary>
/// What the goods of posted sales documents cost, for the income report. Every answer is a cost, and this read checks no permission:
/// the caller must check <see cref="ICostAccess"/> before it asks.
/// </summary>
public interface ISalesCostQuery
{
    /// <summary>
    /// The booked cost per document and product, summed from the stock movements of the documents, so a document's rows add up to its
    /// stored cost exactly (unit cost x quantity does not). Like that stored cost, the cost of a credit note is what came back into
    /// stock and has the same sign as a sale's: the caller subtracts it. A document or product that moved no stock (a service, a
    /// price-only credit note) is absent, and so is a document of another company.
    /// </summary>
    Task<IReadOnlyList<SalesDocumentCost>> CostsAsync(
        IReadOnlyCollection<Guid> invoiceIds,
        IReadOnlyCollection<Guid> creditNoteIds,
        CancellationToken cancellationToken);
}

/// <summary>The cost of one product on one posted invoice or credit note, in the company's base currency.</summary>
public sealed record SalesDocumentCost(Guid DocumentId, Guid ProductId, Money Cost);
