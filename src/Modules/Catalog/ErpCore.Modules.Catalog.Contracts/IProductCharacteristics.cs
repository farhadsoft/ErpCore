using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Contracts;

/// <summary>
/// The values of a product's characteristic (plan 58 part B), for a module that records them on its own lines. It checks no
/// permission; the caller must gate it (Inventory: <c>inventory.write</c>), so a storekeeper needs no <c>catalog.write</c>.
/// </summary>
public interface IProductCharacteristics
{
    /// <summary>
    /// The id of the value of <paramref name="productId"/> with this text, created when the product has none. The text is trimmed and
    /// compared without regard to case. It commits on its own, so a caller that then refuses its document may leave an unused value.
    /// Refused: a product that is not this company's (<c>catalog.not_found</c>) or does not track a characteristic
    /// (<c>catalog.characteristics_not_tracked</c>); a text that is empty, over 100 characters or holds a control or invisible
    /// character (<c>catalog.characteristic_invalid</c>); a text of a deactivated value (<c>catalog.characteristic_inactive</c>).
    /// </summary>
    Task<Result<Guid>> FindOrCreateAsync(Guid productId, string? text, CancellationToken cancellationToken);

    /// <summary>Which of these products of the current company track a characteristic, read in one query.</summary>
    Task<IReadOnlySet<Guid>> TrackedAsync(IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken);

    /// <summary>
    /// The values with these ids in the current company, keyed by id, deactivated ones too, read in one query. An id the company does
    /// not have is absent.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, CharacteristicValue>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>
    /// What each text means for its product, by the rules of <see cref="FindOrCreateAsync"/>, creating nothing: one answer per
    /// question, in the order asked. It does not ask whether the product tracks a characteristic.
    /// </summary>
    Task<IReadOnlyList<Result<CharacteristicMatch>>> MatchAsync(
        IReadOnlyList<(Guid ProductId, string? Text)> asked,
        CancellationToken cancellationToken);
}

/// <summary>One value: whose it is, its text, and whether it may still be received.</summary>
public sealed record CharacteristicValue(Guid ProductId, string Value, bool IsActive);

/// <summary>
/// A text read as a value of a product: <see cref="Id"/> is null when the product does not have it yet. Two texts that are one value
/// have the same <see cref="Key"/>.
/// </summary>
public sealed record CharacteristicMatch(Guid? Id, string Value, string Key);

/// <summary>
/// Which values a module holds stock of. Catalog asks every implementation before it deactivates a value or stops tracking a
/// product's: a deactivated value is received no more (a sales return aside) and an untracked product names none, so nothing may
/// be left under them. With none registered nothing holds anything.
/// </summary>
public interface ICharacteristicStockQuery
{
    /// <summary>Those of these values of the current company that are held, read in one pass.</summary>
    Task<IReadOnlySet<Guid>> HeldAsync(IReadOnlyCollection<Guid> characteristicIds, CancellationToken cancellationToken);
}

/// <summary>
/// The orders that still have to name a value. A sale from an order takes the value of its line, so switching values off under an
/// order that names one would leave the rest of it unsellable (plan 58, part B). With none registered no order names any.
/// </summary>
public interface ICharacteristicOrderQuery
{
    /// <summary>
    /// The numbers of the current company's unfinished orders with a line that names a value, of <paramref name="productId"/> or,
    /// with null, of any product, and still has something to sell: at most <paramref name="take"/>, in the order of their numbers.
    /// </summary>
    Task<IReadOnlyList<string>> NamingAsync(Guid? productId, int take, CancellationToken cancellationToken);
}

/// <summary>The company switch "goods have characteristics", which Inventory keeps.</summary>
public interface ICharacteristicSwitchQuery
{
    Task<bool> IsOnAsync(CancellationToken cancellationToken);
}
