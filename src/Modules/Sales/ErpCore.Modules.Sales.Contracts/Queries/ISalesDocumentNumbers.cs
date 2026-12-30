namespace ErpCore.Modules.Sales.Contracts;

/// <summary>
/// The numbers of posted invoices and credit notes, for a module that keeps only their ids, as Inventory does on the movements a sale
/// or a return posted. Reads only Sales tables. It asks no permission: the caller asks for the sales read right itself.
/// </summary>
public interface ISalesDocumentNumbers
{
    /// <summary>The number of each id that is a posted document of the company; the others are not in the answer.</summary>
    Task<IReadOnlyDictionary<Guid, string>> FindAsync(IReadOnlyCollection<Guid> documentIds, CancellationToken cancellationToken);
}
