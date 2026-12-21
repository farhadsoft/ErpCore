namespace ErpCore.Modules.Inventory.Contracts;

/// <summary>The labels of the current company's warehouses, for a reader that shows stock per warehouse (the stock availability report).</summary>
public interface IWarehouseQuery
{
    /// <summary>
    /// The names of the warehouses that exist in the current company, keyed by id, read in one query. An id the company does not have is
    /// absent.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, string>> GetNamesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);
}
