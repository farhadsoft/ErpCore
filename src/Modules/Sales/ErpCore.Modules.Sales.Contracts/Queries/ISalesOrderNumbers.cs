namespace ErpCore.Modules.Sales.Contracts;

/// <summary>
/// The number of a customer order, for a module that keeps only its id, as Inventory does on a transfer sent from one. Reads only
/// Sales tables. It asks no permission and answers for any order of the company: the caller shows it with a document it already shows.
/// </summary>
public interface ISalesOrderNumbers
{
    /// <summary>The number of the order, or null when the company has no such order or it has no number.</summary>
    Task<string?> FindAsync(Guid orderId, CancellationToken cancellationToken);
}
