using System.Data.Common;

namespace ErpCore.Modules.Catalog.Contracts;

/// <summary>
/// The question Catalog asks before it unposts a price document: does any posted document of another module still stand on a price
/// this one wrote? Catalog takes every registered answerer; with none registered nothing depends (GH #775).
/// Two steps, so that nothing waits for a second connection while the company's price lock is held: <see cref="AccessAsync"/> is
/// called <b>before</b> Catalog opens its transaction and settles what the caller may see; <see cref="PostedAsync"/> is called under the
/// lock and reads on the connection and transaction it is given.
/// </summary>
public interface IPriceDocumentDependants
{
    /// <summary>What the caller may have named in the refusal. Called before the transaction and the lock; may read the caller's rights.</summary>
    Task<DependantsAccess> AccessAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The posted documents of the current company that carry the price document's mark: the total and the products of the price
    /// document they stand on (everyone who may unpost gets both), and at most <paramref name="take"/> of them, named only as
    /// <paramref name="access"/> allows. Reads on <paramref name="transaction"/>'s connection and opens none of its own.
    /// </summary>
    Task<PriceDocumentDependantsResult> PostedAsync(
        Guid priceDocumentId,
        int take,
        DependantsAccess access,
        DbTransaction transaction,
        CancellationToken cancellationToken);
}

/// <summary>
/// What a caller may have named: nothing, or the documents of some places. <see cref="WarehouseIds"/> null means every place; it is read
/// only when <see cref="MayName"/> is true.
/// </summary>
public sealed record DependantsAccess(bool MayName, IReadOnlyCollection<Guid>? WarehouseIds)
{
    public static DependantsAccess Nothing { get; } = new(false, null);
}

/// <summary>How many posted documents depend on a price document, which of its products they took, and the first of them.</summary>
public sealed record PriceDocumentDependantsResult(int Total, IReadOnlyList<Guid> ProductIds, IReadOnlyList<PriceDocumentDependant> Items);

/// <summary>One dependant, as it is named to the user: its kind, number and date, and the products whose price it took.</summary>
public sealed record PriceDocumentDependant(string Kind, Guid Id, string Number, DateOnly Date, IReadOnlyList<Guid> ProductIds);
