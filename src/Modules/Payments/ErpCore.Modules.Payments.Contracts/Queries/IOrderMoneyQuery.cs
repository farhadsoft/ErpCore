namespace ErpCore.Modules.Payments.Contracts;

/// <summary>
/// What money taken in advance on a customer order means for the order itself. Sales asks it before it changes, marks, deletes or sells
/// an order, under the order's lock, which every advance write takes too: the answer stays true until the asker commits.
/// </summary>
public interface IOrderMoneyQuery
{
    /// <summary>The state of the order's money; an order nobody paid anything on has none of the three.</summary>
    Task<OrderMoneyState> GetAsync(Guid orderId, CancellationToken cancellationToken);

    /// <summary>
    /// What was taken on the order less what was given back, whether or not an invoice used it. An amount: the asker shows it only to a
    /// caller who may read payments.
    /// </summary>
    Task<decimal> NetReceivedAsync(Guid orderId, CancellationToken cancellationToken);

    /// <summary>
    /// The amounts behind the paid state of orders, read for many at once. They are money: Sales passes them on only to a caller who may
    /// read payments. <paramref name="invoiceIds"/> are the posted invoices of these orders.
    /// </summary>
    Task<OrderMoneyAmounts> AmountsAsync(
        IReadOnlyCollection<Guid> orderIds,
        IReadOnlyCollection<Guid> invoiceIds,
        CancellationToken cancellationToken);
}

/// <summary>
/// In the company's base currency, and only where there is something: <paramref name="Held"/> by order is what was taken in advance and
/// is neither given back nor used; <paramref name="PaidOnInvoice"/> by invoice is its payments and the advance money used on it, less
/// what was given back.
/// </summary>
public sealed record OrderMoneyAmounts(
    IReadOnlyDictionary<Guid, decimal> Held,
    IReadOnlyDictionary<Guid, decimal> PaidOnInvoice);

/// <summary>
/// The answer names no amount, so it may be used for a caller who may not read payments. <paramref name="Recorded"/>: a row was written
/// on the order, even if all of it was given back since. <paramref name="Held"/>: some money is neither given back nor used on an
/// invoice. <paramref name="NetReceived"/>: more was taken than given back, whether or not an invoice used it.
/// </summary>
public sealed record OrderMoneyState(bool Recorded, bool Held, bool NetReceived);
