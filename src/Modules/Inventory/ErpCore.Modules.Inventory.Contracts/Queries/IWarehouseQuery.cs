namespace ErpCore.Modules.Inventory.Contracts;

/// <summary>
/// The warehouses of the current company as other modules need them: their labels for a reader that shows stock per warehouse, and the
/// active ones for a payment that names the till it went into.
/// </summary>
public interface IWarehouseQuery
{
    /// <summary>
    /// The names of the warehouses that exist in the current company, keyed by id, read in one query. An id the company does not have is
    /// absent.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, string>> GetNamesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>The ids of the current company's active warehouses, in no particular order; empty when it has none.</summary>
    Task<IReadOnlyList<Guid>> ListActiveIdsAsync(CancellationToken cancellationToken);
}
