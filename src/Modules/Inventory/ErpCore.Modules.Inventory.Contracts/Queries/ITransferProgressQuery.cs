namespace ErpCore.Modules.Inventory.Contracts;

/// <summary>Where the goods of some transfers are, for the module they were posted for.</summary>
public interface ITransferProgressQuery
{
    /// <summary>
    /// One row per transfer document, product and characteristic, read in one statement: a receipt recorded between two reads would
    /// count its goods as neither on the way nor taken in, and more than was ordered could be sent. A transfer posted in one step is
    /// taken in whole.
    /// </summary>
    Task<IReadOnlyList<TransferProgress>> OfAsync(
        IReadOnlyCollection<Guid> documentIds,
        CancellationToken cancellationToken);
}

/// <summary>What happened to one product of one transfer.</summary>
/// <param name="Sent">What left the source.</param>
/// <param name="TakenIn">What the target has taken in, good and damaged.</param>
/// <param name="WrittenOff">What was written off as lost.</param>
/// <param name="OnTheWay">What is in no warehouse yet. Goods confirmed back at the source are neither here nor taken in.</param>
public sealed record TransferProgress(
    Guid DocumentId,
    string Number,
    DateOnly DocumentDate,
    Guid ProductId,
    Guid? CharacteristicId,
    decimal Sent,
    decimal TakenIn,
    decimal WrittenOff,
    decimal OnTheWay);
