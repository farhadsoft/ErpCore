using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Contracts;

/// <summary>
/// What the payments module asks about a customer order it takes money on. A writer asks under the order's lock (<see cref="OrderLock"/>),
/// so the answer stays true until it commits.
/// </summary>
public interface ICustomerOrderQuery
{
    /// <summary>The order, or null when the company has none with this id. It does not ask whether the member may see its shop: the caller does.</summary>
    Task<CustomerOrderInfo?> GetAsync(Guid orderId, CancellationToken cancellationToken);

    /// <summary>The numbers of these orders by their ids; an id the company has no order for is left out. The caller has checked whose orders they are.</summary>
    Task<IReadOnlyDictionary<Guid, string>> NumbersAsync(IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken);

    /// <summary>
    /// What the goods not yet on a posted invoice are worth at the order's prices and discounts, each line rounded as its invoice line
    /// will be on <paramref name="onDate"/>. No VAT is added: nothing is taken in advance by a VAT payer. Zero for an unknown order.
    /// </summary>
    Task<Result<Money>> OpenValueAsync(Guid orderId, DateOnly onDate, CancellationToken cancellationToken);

    /// <summary>
    /// Whether the signed-in member may take the first money on the order: money fixes its prices, so a member with a price limit needs
    /// every line at or above their lowest price today. Refused as a sale is, naming the first line that fails. The answer is the audit entry
    /// of what only an override let through, null when there is nothing to record: the caller writes it in its own transaction.
    /// </summary>
    Task<Result<PriceLimitEntry?>> CheckPricesTodayAsync(Guid orderId, CancellationToken cancellationToken);
}

/// <summary>One customer order. <paramref name="WarehouseId"/> is the shop it is sold from, null when it names none.</summary>
public sealed record CustomerOrderInfo(Guid Id, Guid CustomerId, Guid? WarehouseId, bool DeletionMarked);

/// <summary>
/// The audit entry of prices below a limit that an override let through, as Sales words it. It names the lines, the products and the rule,
/// never an amount.
/// </summary>
public sealed record PriceLimitEntry(string EntityType, Guid DocumentId, string Action, IReadOnlyList<KeyValuePair<string, string>> Fields);
