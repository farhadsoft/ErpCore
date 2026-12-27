namespace ErpCore.Modules.Sales.Contracts;

/// <summary>
/// What the global search finds among the sales documents. Each method applies what its list applies, the member's locations included,
/// before the limit, so a member's own hits are not crowded out by another shop's. The caller has checked <c>sales.read</c>.
/// </summary>
public interface ISalesSearchQuery
{
    /// <summary>Customer orders by number or customer, newest first.</summary>
    Task<IReadOnlyList<SalesSearchHit>> OrdersAsync(SalesSearch search, CancellationToken cancellationToken);

    /// <summary>Invoices, drafts too, by number, customer or the buyer's name printed at posting, newest first.</summary>
    Task<IReadOnlyList<SalesSearchHit>> InvoicesAsync(SalesSearch search, CancellationToken cancellationToken);

    /// <summary>Credit notes, drafts too, as <see cref="InvoicesAsync"/>.</summary>
    Task<IReadOnlyList<SalesSearchHit>> CreditNotesAsync(SalesSearch search, CancellationToken cancellationToken);
}

/// <summary>
/// One search of the sales documents: <paramref name="Text"/> matches numbers and the buyer's printed name;
/// <paramref name="Customers"/> are the customers it names now.
/// </summary>
public sealed record SalesSearch(string Text, IReadOnlyCollection<Guid> Customers, int Limit);

/// <summary>
/// One sales document a search found, without any amount. A draft invoice has no <see cref="Number"/> and no <see cref="BuyerName"/>.
/// </summary>
public sealed record SalesSearchHit(Guid Id, string? Number, DateOnly Date, Guid CustomerId, string? BuyerName);
