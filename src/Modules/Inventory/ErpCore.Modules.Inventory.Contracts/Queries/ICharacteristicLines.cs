using ErpCore.SharedKernel;

namespace ErpCore.Modules.Inventory.Contracts;

/// <summary>
/// What a module that writes its own lines asks about the characteristics on them (plan 58, part B): a series, say. A sale and an
/// order line name one as a stock posting does, and are refused by the same rules when they are saved.
/// </summary>
public interface ICharacteristicLines
{
    /// <summary>
    /// Why the values named or left out on these lines cannot be taken, with the codes a stock posting answers, the field pointing at
    /// the line's place in the list. With the company's switch off no line names one; with it on, a line of a product that tracks a
    /// characteristic names one of that product's values, a deactivated one too, and no other line does.
    /// </summary>
    Task<Error?> RefusalAsync(IReadOnlyList<CharacteristicLine> lines, CancellationToken cancellationToken);

    /// <summary>
    /// How much of each value of these products is in one warehouse in the New state, the one a line that names no state takes. Values
    /// with nothing are not listed; a value below zero is.
    /// </summary>
    Task<IReadOnlyList<CharacteristicQuantity>> InWarehouseAsync(
        Guid warehouseId,
        IReadOnlyCollection<Guid> productIds,
        CancellationToken cancellationToken);
}

/// <summary>One line as far as its characteristic is concerned.</summary>
public sealed record CharacteristicLine(Guid ProductId, Guid? CharacteristicId);

/// <summary>The quantity of one value of one product.</summary>
public sealed record CharacteristicQuantity(Guid ProductId, Guid CharacteristicId, decimal Quantity);
